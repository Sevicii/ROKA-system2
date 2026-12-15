# ROKA Employee Leave & Overtime Management: Demo Script and Study Guide

This guide has two jobs:

1. **A demo script.** Starting from an almost empty database, it walks through every business process in an order that builds on itself.
2. **A study guide.** For every step it explains what happens in the code, from the button you click to the SQL that runs and back to what appears on screen. It also explains how the database is built and why we used Dapper instead of Entity Framework migrations.

> All file links are relative to this `Documents` folder. Line numbers point to the code as it is now. If someone edits a file, search for the method name instead.

---

## Contents

- [Part A: Setup (before the demo)](#part-a-setup-before-the-demo)
- [Part B: The big picture (learn this first)](#part-b-the-big-picture-learn-this-first)
- [Part C: The demo script](#part-c-the-demo-script)
  - [Step 1: Log in and get sent to the right dashboard](#step-1-log-in-and-get-sent-to-the-right-dashboard)
  - [Step 2: Create the leave types](#step-2-create-the-leave-types-leave-configuration)
  - [Step 3: Create accounts](#step-3-create-accounts-accounts--profiles)
  - [Step 4: First login and the forced password change](#step-4-first-login-and-the-forced-password-change)
  - [Step 5: An employee files requests](#step-5-an-employee-files-requests)
  - [Step 6: Who reviews it? Routing](#step-6-who-reviews-it-routing)
  - [Step 7: Team Coverage and re-routing](#step-7-team-coverage-and-re-routing) (7a departments, 7b Manager away)
  - [Step 8: The Manager reviews](#step-8-the-manager-reviews)
  - [Step 9: The Admin Review Queue](#step-9-the-admin-review-queue-claim-then-decide)
  - [Step 10: Leave Balances](#step-10-leave-balances) (10a year-end carryover)
  - [Step 11: Reports and CSV export](#step-11-reports-and-csv-export)
  - [Step 12: Audit Log](#step-12-audit-log)
  - [Step 13: Account lifecycle](#step-13-account-lifecycle-deactivate-reset-password-log-out)
- [Part D: How the database is built, and why](#part-d-how-the-database-is-built-and-why)
- [Part E: Why Dapper instead of Pomelo + EF Core migrations](#part-e-why-dapper-instead-of-pomelo--ef-core-migrations)
- [Part F: Questions the panel may ask](#part-f-questions-the-panel-may-ask)
- [Appendix: Every business rule (R-number) and where it lives](#appendix-every-business-rule-r-number-and-where-it-lives)

---

## Part A: Setup (before the demo)

### A.1 Build the database (2 scripts)

Open MySQL Workbench and run, **in this order**:

| # | Script | What it does |
|---|---|---|
| 1 | [`Database/01_create_schema.sql`](../Database/01_create_schema.sql) | **Deletes** `roka_ems` if it exists, then creates every table, key, index and view |
| 2 | [`Database/02_seed_data.sql`](../Database/02_seed_data.sql) | Adds the only starting data (below) |

After script 02 the database contains **only** this:

| What | Details |
|---|---|
| 3 departments | Human Resources, IT, Finance. **None has a fallback manager**, so all three are "Uncovered". |
| 2 Super Admins | Rafael Santos `super.admin@roka.local`, Bianca Lim `super.admin2@roka.local` (both in Human Resources) |
| 1 Manager | Mark Dela Cruz `mark.delacruz@roka.local` (in IT, but he covers no department yet) |
| Password | `Password123!` for all three |
| Leave types | **None.** You create them in Step 2. |
| Leave balances, requests | **None.** |

Why these, and nothing else?
- **Departments** have no "create" page in the app, so they must be seeded.
- **Super Admins** can never be created or promoted from inside the app. That is a security rule (R15). The very first Super Admins have to come from setup.
- **Two Super Admins**, because a Super Admin's own request must be decided by *another* Super Admin (R11).
- Everything else (leave types, HR Admin, employees, coverage, requests) has a page, so the demo creates it live. That way the demo proves those pages work.

Script 02 is safe to run twice: each `INSERT … WHERE NOT EXISTS` skips rows that are already there.

### A.2 Start the app

1. Check the connection string in [`appsettings.json`](../appsettings.json): `Server=localhost;Database=roka_ems;User=root;Password=…`.
2. Run the project in Visual Studio (or `dotnet run`).
3. Open the URL it prints. `/` sends you to the login page.

> **Warning:** the Playwright tests (in `ROKA-Employee-Management.Tests`) add their own "ELOMS QA" department and test users E-000 and E-001 to the same database. If you ran the tests, run 01 + 02 again before you present.

### A.3 People you will create during the demo

Use one temporary password for everyone: `Welcome123`. It meets the policy of 8–64 characters with at least one letter and one number.

| Name | Email | Role | Department | Reports to |
|---|---|---|---|---|
| Hana Villanueva | `hana.villanueva@roka.local` | HR Admin | Human Resources | (nobody) |
| Ana Reyes | `ana.reyes@roka.local` | Employee | IT | Mark Dela Cruz |
| Ben Cruz | `ben.cruz@roka.local` | Employee | Finance | **No manager** |

Tip: keep **two browsers** open (for example Chrome plus an Incognito window). Then you can stay logged in as an admin in one and as an employee or manager in the other.

---

## Part B: The big picture (learn this first)

### B.1 The layers

Every feature follows the same path. If you understand this once, you understand all 13 steps.

```
 Browser                         Server (ASP.NET Core MVC)                                    MySQL
┌───────────────┐  HTTP   ┌────────────┐   ┌──────────────────┐   ┌─────────────────────┐   ┌───────────┐
│ View (.cshtml)│ ──────► │ Controller │──►│ Service          │──►│ Repository (Dapper) │──►│ Tables    │
│ + page JS     │         │ who may    │   │ THE BUSINESS     │   │ only SQL: read,     │   │ + 2 views │
│ (fetch POST)  │ ◄────── │ call this? │◄──│ RULES (R1…R61)   │◄──│ write, transactions │◄──│           │
└───────────────┘  JSON   └────────────┘   └──────────────────┘   └─────────────────────┘   └───────────┘
```

| Layer | Folder | Its only job | Example |
|---|---|---|---|
| **View** | `Views/` | Shows HTML. It is built on the server with Razor (`.cshtml`) from a *view model*. | `Views/Manager/Index.cshtml` |
| **Page JS** | `wwwroot/js/` | Opens dialogs, checks the form quickly, sends `fetch` POSTs, shows toasts. | `wwwroot/js/portal.js` |
| **Controller** | `Controllers/` | Receives the HTTP request, checks the **role** (`[Authorize]`), reads the user id from the login cookie, calls one service method, and turns its answer into HTTP. | `ManagerController.Decide` |
| **Service** | `Services/` | **Every business rule lives here.** It decides *whether* the action is allowed and gives back a `RequestResult`. | `RequestService.ReviewAsync` |
| **Repository** | `Data/` | **Only SQL** (Dapper). It does not decide anything; it reads or writes rows, sometimes inside a transaction. | `RequestRepository.ApproveLeaveAsync` |
| **Database** | `Database/` | Stores data. It guarantees keys, foreign keys, UNIQUE and NOT NULL, and **nothing else** (no triggers, no procedures). | `leave_requests` |

All services and repositories are registered in [`Program.cs`](../Program.cs) lines 14-37 with `AddScoped`. ASP.NET Core then creates them and passes them into constructors. This is called **dependency injection**.

### B.2 One rule-checking pattern everywhere: `RequestResult`

Every service action returns a `RequestResult(Ok, StatusCode, Message)`, defined in [`Services/RequestService.cs:18-25`](../Services/RequestService.cs#L18-L25):

| Factory | HTTP code | Meaning | Example message |
|---|---|---|---|
| `Success` | 200 | it worked | "#LV-001 approved." |
| `Invalid` | 400 | bad input | "Enter a reason for the rejection." |
| `Forbidden` | 403 | not allowed | "You can't review your own request. …" |
| `NotFound` | 404 | does not exist (or isn't yours) | "This request no longer exists." |
| `Conflict` | 409 | someone changed it meanwhile | "Request #LV-001 has already been reviewed and can no longer be changed." |

The controller turns it into JSON with one line: `return StatusCode(result.StatusCode, new { message = result.Message });`.

### B.3 How a button click reaches the server (the same in every page script)

1. The view prints a hidden anti-forgery token: `@Html.AntiForgeryToken()`.
2. The page JS reads it from `input[name="__RequestVerificationToken"]`. It sends it in the `RequestVerificationToken` header, with the form values as `application/x-www-form-urlencoded`. A request with a file attachment is sent as multipart `FormData` instead.
3. The action has `[ValidateAntiForgeryToken]`. A forged request from another site has no valid token, so it is refused. This is protection against **CSRF**.
4. The JS reads the `{ message }` JSON:
   - **Success:** it saves the message in `sessionStorage`, **reloads the page**, and shows the message as a green toast after the reload. The reload means the screen always shows what is really in the database.
   - **Error:** it shows the message in red inside the open dialog. On 404 or 409 it reloads, because the data changed.
5. If the reply is not JSON (for example, the login cookie expired and the server redirected to the login page), the JS shows "Your session has ended. Please sign in again."

Login, change password and logout are the exception. They are classic HTML `<form method="post">` pages: the server either re-renders the form with an error or redirects.

### B.4 Who is logged in: the cookie

After login, [`AccountController.Login`](../Controllers/AccountController.cs#L33-L81) stores four *claims* in an encrypted cookie: employee id (`NameIdentifier`), name, email and **role**. On every later request:
- `[Authorize(Roles = "Manager")]` on `ManagerController` lets only Managers in. `AdminController` uses `Roles.AdminRoles` = `"Admin,Super Admin"`.
- Controllers read the user's id from the cookie. **The id is never taken from the form**, so nobody can act as someone else by editing the HTML.
- The four roles are stored exactly like this in `employees.access_role`: `Employee`, `Manager`, `Admin` (shown on screen as **HR Admin**), and `Super Admin` ([`Services/Roles.cs`](../Services/Roles.cs)).

### B.5 Request keys

The three request types live in three tables, so their ids can repeat. The app shows a key with a prefix ([`Services/RequestKeys.cs`](../Services/RequestKeys.cs)):
- `#LV-001` for leave
- `#OT-001` for overtime
- `#UT-001` for undertime

---

## Part C: The demo script

Each step has three parts:
- **Do**: what you click and type.
- **Expect**: what appears. The messages were checked against the running app.
- **Behind the scenes**: what to explain when asked.

---

### Step 1: Log in and get sent to the right dashboard

**Do**
1. Log in as `super.admin@roka.local` with the wrong password `wrongpass`.
2. Log in again with `Password123!`.

**Expect**
1. The form stays open with **"Invalid email or password."**
2. You land on **/Admin** (the Admin dashboard). The left menu shows Dashboard, Accounts & Profiles, Leave Configuration, Leave Balances, Admin Review Queue, Team Coverage, My Requests, Reports, Audit Log and Request History.
3. On the dashboard, the Department Coverage card shows "3 Teams", and the table lists all three teams as **Uncovered / Routes to Admin**.

**Behind the scenes**
1. **View:** [`Views/Account/Login.cshtml`](../Views/Account/Login.cshtml) is a normal POST form. [`wwwroot/js/login.js`](../wwwroot/js/login.js) only checks the form in the browser ("Email is required.", "Enter a valid email address.") and adds the show/hide password toggle.
2. **Controller:** [`AccountController.Login` (POST)](../Controllers/AccountController.cs#L33-L81) runs these checks in order:
   1. The form is filled in.
   2. `UserRepository.FindByEmailAsync` runs one SELECT: `user_accounts` JOIN `employees` WHERE `login_email = @Email` ([`Data/UserRepository.cs:33-53`](../Data/UserRepository.cs#L33-L53)).
   3. `PasswordPolicy.Verify` checks the password with **BCrypt** (library `BCrypt.Net-Next`).
      - Unknown email and wrong password give **the same message** on purpose, so an attacker cannot find out which emails exist.
   4. Both `employees.employment_status` and `user_accounts.account_status` must be `Active`. Otherwise: "Your account is inactive. Contact your HR administrator."
      - The password is checked *first*, so this message only reaches someone who knows the password.
   5. The role must have a dashboard.
3. **Cookie:** on success it signs in with the four claims. If `must_change_password` is TRUE it adds one more claim (see Step 4).
4. **Redirect:** `RedirectToDashboard` ([`AccountController.cs:217-228`](../Controllers/AccountController.cs#L217-L228)) sends Employee to `/Dashboard`, Manager to `/Manager`, and HR Admin or Super Admin to `/Admin`.
5. **The dashboard page:** [`AdminController.Index`](../Controllers/AdminController.cs#L49-L53) calls `AdminService.BuildDashboardAsync`, which runs three reads in [`Data/AdminRepository.cs`](../Data/AdminRepository.cs):
   - the stat counts;
   - the coverage of each department;
   - the Admin queue preview.
   - A team is **covered** only when its fallback manager is *eligible*: a Manager whose record and login are Active and who is available for review ([`Data/CoverageSql.cs:19-21`](../Data/CoverageSql.cs#L19-L21)). Right now no department has a fallback, so all 3 are uncovered.
6. **No audit event** is written for a login.

---

### Step 2: Create the leave types (Leave Configuration)

**Do:** as the Super Admin, open **Leave Configuration** and add:

| Name | Paid | Annual entitlement | Max carryover | Signed adjustments |
|---|---|---|---|---|
| Vacation Leave | Paid | 15 | 5 | Yes |
| Sick Leave | Paid | 15 | 0 | Yes |
| Emergency Leave | Paid | 5 | 0 | No |
| Bereavement Leave | Paid | 3 | 0 | Yes |

Then switch **Bereavement Leave** to **Inactive**, and switch it back on if you like. Try adding "vacation leave" (lower case) again.

**Expect**
- "Vacation Leave added and active. Every employee now has 15 days of it for 2026 and 2027." The years are this year and next year.
- Deactivating: "Bereavement Leave is inactive. Employees can no longer request it; existing requests and balances are kept."
- Duplicate name: **"A leave type with that name already exists."** The check ignores upper and lower case.

**Behind the scenes**
- **Flow:** [`leaveconfig.js`](../wwwroot/js/leaveconfig.js) POSTs to `/Admin/CreateLeaveType`. Then [`AdminController.CreateLeaveType`](../Controllers/AdminController.cs#L138-L143) calls [`AdminLeaveConfigService.CreateAsync`](../Services/AdminLeaveConfigService.cs), which calls [`AdminLeaveConfigRepository.CreateLeaveTypeAsync`](../Data/AdminLeaveConfigRepository.cs#L107-L140).
- **Rules, in order:**
  - R21: the caller is an Active Admin.
  - R22: valid fields (name 1-50 characters, whole days 0-365).
  - R23: the name is unique.
- **One transaction** does three things:
  1. `INSERT INTO leave_types`.
  2. **R25:** `AddMissingBalancesAsync` inserts a row in `employee_leave_balances` for **every employee × this year and next year**, using the default entitlement.
  3. Writes the audit event `leave_type.created`.
  - If any part fails, nothing is saved.
- **This is why the seed has no leave types.** As soon as you create one, the 2 Super Admins and Mark have balances for it. You can check in Workbench: `SELECT * FROM employee_leave_balances;`.
- **R24:** a leave type cannot be deactivated while requests of that type are still Pending. The message is "… still has N pending request(s). Approve or reject them first, then deactivate it."
- **R26:** leave types are **never deleted** (there is no DELETE in the code), because old requests still point to them.
- Changing the entitlement later only affects *new* balances: "… existing balances were not changed."

---

### Step 3: Create accounts (Accounts & Profiles)

**Do:** as the Super Admin, open **Accounts & Profiles → New Account**.
1. Create **Hana Villanueva**: role **HR Admin**, department Human Resources, temporary password `Welcome123`. You can also press **Generate**, which makes a random 12-character password.
2. Create **Ana Reyes**: role **Employee**, department **IT**. Open the Manager list: it shows **Mark Dela Cruz**. Pick him.
3. Create **Ben Cruz**: role **Employee**, department **Finance**. Open the Manager list: Mark is **not** offered, only "No manager (department fallback)". Leave it that way.

**Expect**
- "Account created for Ana Reyes (EMP-0005). Give them the temporary password you set. They will be asked to change it at first login." The number continues from the seeded EMP-0001 to EMP-0003; Hana gets EMP-0004.
- The Manager list only offers Managers **from the department you chose**.

**Behind the scenes**
- **Flow:** [`accounts.js`](../wwwroot/js/accounts.js) POSTs to `/Admin/CreateAccount`. Then [`AdminController.CreateAccount`](../Controllers/AdminController.cs#L95-L100) calls [`AdminAccountService.CreateAsync`](../Services/AdminAccountService.cs#L97-L127), which calls [`AdminAccountRepository.CreateAccountAsync`](../Data/AdminAccountRepository.cs#L228-L294).
- **Rules, in order:**
  - **R14:** the caller is an Active Admin.
  - **R16:** every field is valid (names, email, wage, employment type, a hire date at most one year ahead).
  - **R15 permission matrix:** an HR Admin may create only Employees and Managers. Only a Super Admin may create an HR Admin. **Nobody** can create a Super Admin in the app.
  - **Password policy:** 8-64 characters, with at least one letter and one number.
  - **The department must be active.**
  - **R17 reporting line:** a Manager or HR Admin reports to nobody. An Employee reports to an Active Manager **of the same department**, or to nobody.
    - The browser already filters the list (`fillManagers` in `accounts.js`). The **server checks it again** ([`AdminAccountService.cs:341-351`](../Services/AdminAccountService.cs#L341-L351)), so editing the HTML does not get around it. That is *defense in depth*. A forged request gets "The manager must be in the same department."
  - **R18:** an email can be used by only one person.
- **One transaction** does five things:
  1. Works out the next employee number: `MAX(number) + 1`, formatted as `EMP-0005`.
  2. `INSERT employees`.
  3. `INSERT user_accounts` with the **BCrypt hash** (never the password itself) and **`must_change_password = TRUE`**.
  4. Inserts leave balances for every **active** leave type, this year and next year.
  5. Writes the audit event `account.created`.

---

### Step 4: First login and the forced password change

**Do:** in the second browser, log in as `ben.cruz@roka.local` / `Welcome123`. Try to open `/Dashboard` by typing it into the address bar. Then change the password, for example to `BenPass2026`.

**Expect**
- You land on **/Account/ChangePassword** with the notice "You must set a new password before continuing. …". Typing `/Dashboard` sends you straight back to this page.
- After a successful change you land on **/Dashboard** with the toast "Your password was changed."
- If the new password equals the old one: "Choose a new password that is different from your current one."

**Behind the scenes**
- **Login:** saw `must_change_password = TRUE`, so it added the claim `roka:must_change_password` to the cookie and redirected to ChangePassword.
- **The filter:** [`MustChangePasswordFilter`](../Services/MustChangePasswordFilter.cs) is a **global filter** (registered in `Program.cs` line 10), so it runs before *every* controller action. While that claim exists, only ChangePassword, Logout, Login and AccessDenied are allowed. Any other page redirects to ChangePassword. A JSON request gets a 403 instead. This is rule **R56**.
- **The save:** [`AccountController.ChangePassword` (POST)](../Controllers/AccountController.cs#L104-L145) checks, in order:
  1. The current password is correct (BCrypt).
  2. The new password meets the policy.
  3. The confirmation matches.
  4. The new password differs from the old one.
- **One transaction** in [`UserRepository.ChangeOwnPasswordAsync`](../Data/UserRepository.cs#L79-L99):
  - `UPDATE user_accounts SET password_hash = …, must_change_password = FALSE, password_changed_at = NOW()`;
  - audit event `account.password_changed`, which holds only the name, **never the password or hash**.
- **Then** the cookie is re-issued **without** the must-change claim, so the filter stops blocking.

Now log in as **Ana** the same way and change her password too.

---

### Step 5: An employee files requests

**Do:** as **Ana** (IT, reports to Mark), open **My Requests → New Request**:
1. **Leave:** Vacation Leave, 2 days next week, reason "Family event". Optionally attach a small PDF, JPG or PNG.
2. **Overtime:** tomorrow 18:00–20:00, reason "Server migration".
3. **Undertime:** a day this week, 15:00–17:00, reason "Dentist".
4. Show the checks:
   - a leave starting **yesterday**: "The start date cannot be in the past.";
   - Emergency Leave for **10 days** (only 5 exist): "You asked for 10 day(s) of Emergency Leave in 2026, but only 5 day(s) are available for 2026.";
   - an Overtime where the end is before the start: "The end time must be after the start time."
5. **Leave across New Year:** Vacation Leave from **Dec 29 to Jan 2** (this year into next).
6. Edit one Pending request (change the reason), then delete another one.

**Expect**
- "Leave request #LV-001 submitted for review." (Ana has a manager.)
- The New Year leave: "Leave request submitted. It crosses Dec 31, so it was split into 2 linked requests: #LV-00x (Dec 29, 2026 – Dec 31, 2026) and #LV-00y (Jan 1, 2027 – Jan 2, 2027). Submitted for review."
- The Dashboard shows the balances for this year **and** next year. Click a balance tile to see Total / Used / Available / Waiting for review.

**Behind the scenes**
- **Flow:** [`myrequests.js`](../wwwroot/js/myrequests.js) POSTs to `/Requests/CreateMyRequest`. Then [`RequestsController.CreateMyRequest`](../Controllers/RequestsController.cs#L84-L92) (Employee only, max 6 MB) calls `AdminMyRequestsService.SubmitForEmployeeAsync`, which checks the role and calls [`RequestService.SubmitAsync`](../Services/RequestService.cs#L78-L138).
- **Rules, in this exact order:**

| Rule | What is checked |
|---|---|
| **R1** | The employee record **and** the login are Active |
| **R2** | A reason is given, at most 1000 characters |
| **R3** (leave) | Type chosen and active; dates given; end ≥ start. The span is **cut at every Dec 31** (`SplitByCalendarYear`, lines 301-313). **Each year's piece is checked against that year's balance**: Available = entitlement + carryover + adjustment − **Approved** days. Pending days do **not** reserve credits. |
| **R4** (OT/UT) | Start and end given, end after start, whole minutes |
| **R9** | Nothing starts in the past (compared with the server clock) |
| **R10** | Attachment: leave only, one file, PDF/JPG/PNG, at most 5 MB. The server also checks the file's **first bytes** (magic bytes such as `%PDF`), not only the extension. |
| **R5** | Chooses the reviewer (Step 6) |

- **Saving a leave:** [`RequestRepository.InsertLeaveSegmentsAsync`](../Data/RequestRepository.cs#L237-L276), in **one transaction**:
  - One `INSERT INTO leave_requests` per year segment. Segment 2 points to segment 1 through `linked_leave_request_id`.
  - `wage_per_day_applied` copies the employee's **current** wage. That is a snapshot, so a later raise does not change old requests.
  - If there is a file, the row in `leave_request_attachments` is inserted in the same transaction.
- **Where the file goes:** it is saved *before* the transaction, to disk at `App_Data/attachments`, **outside `wwwroot`**, so nobody can download it by guessing a URL. It gets a random GUID name. If the database insert fails, the file is deleted again.
- **Overtime and undertime:** `InsertTimeRequestAsync` inserts the row and the audit event `routing.assigned`, in one transaction.
- **Edit and delete (R6, R8):** only **your own, Pending** request. The SQL itself says `… WHERE id = @Id AND employee_id = @Me AND status = 'Pending'`. If 0 rows change, someone decided it meanwhile, so you get a 409.
  - A delete also removes the file: the database row goes through `ON DELETE CASCADE`, and the service deletes the file from disk.
  - An edit cannot cross Dec 31. You must delete and refile instead.
- **The dashboard numbers come from views:** `v_employee_leave_balances` calculates Total / Used / Pending live (Part D explains why).
- **Audit:** filing writes one `routing.assigned` event per saved row, inside the same transaction: one per leave segment (so a split leave writes two) and one for an overtime or undertime. The Audit Log shows it as "Routed #LV-00x (Ana Reyes, IT) to Mark Dela Cruz" or "… to Admin Queue". The actor is empty because the system did the routing, not a person.

---

### Step 6: Who reviews it? Routing

**Do:** log in as **Ben** (Finance, no manager) and file an **Overtime** for tomorrow 18:00–20:00. Also file a leave.

**Expect**
- "Overtime request #OT-00x submitted. **It will be reviewed by an Admin.**"
- As the Super Admin, the dashboard's **Pending Admin Review** count goes up, and the request shows in the Admin Review Queue as **"Unassigned (Claimable)"**.

**Behind the scenes:** rule **R5**, `RequestService.ChooseReviewer` (search for the method name):

```csharp
if (requester.AccessRole != "Employee") return null;                                       // Managers and admins: an Admin decides
if (requester.ManagerId != null && requester.ManagerEligible) return requester.ManagerId;  // own manager, if they can review
if (requester.FallbackManagerId != null && requester.FallbackEligible) return requester.FallbackManagerId; // else the department's fallback
return null;                                                                               // else the Admin queue
```

- `ManagerId` is `employees.manager_id`. `FallbackManagerId` is `departments.fallback_manager_id`. Both are read in one query (`RequestRepository.GetRequesterAsync`).
- `ManagerEligible` / `FallbackEligible` are worked out in that same SQL with `CoverageSql.EligibleManager`: the person is still a **Manager**, both their employee row and their login are **Active**, and `review_available = TRUE` (not marked away). So a request is **never** sent to someone who cannot open it. This is the same test Team Coverage uses (Step 7).
- **Ana** goes to Mark (her `manager_id`).
- **Ben** has no manager, and Finance has no fallback, so the result is `NULL`. `assigned_reviewer_id = NULL` means "**waiting in the Admin queue**".
- A Manager's or Admin's own request is always `NULL`, so an administrator decides it.

---

### Step 7: Team Coverage and re-routing

**Do:** as the Super Admin, open **Team Coverage**. All 3 teams show **Uncovered → Admin Queue**. Click **Assign Fallback** (top right), choose **Finance** and **Mark Dela Cruz**, add the note "Mark covers Finance", then click **Review change**. Read the preview, then click **Confirm change**.

**Expect**
- Preview: "Finance: set Mark Dela Cruz as the fallback Manager" and "N pending requests will go to Mark Dela Cruz."
- Save: "Mark Dela Cruz is now the fallback Manager of Finance. N pending requests now go to Mark Dela Cruz."
- Finance is now **Covered**. Ben's waiting requests now show under **Mark's** dashboard.
- The matrix's **Action** column has only an **Edit** button per row, for the department itself (Step 7a). Assigning or changing a fallback is always done with **Assign Fallback** at the top; when you choose a department there, its current fallback is pre-selected.

**Behind the scenes**
- **Two calls:**
  - `PreviewCoverage` only **reads**, so you see the effect before you commit to it.
  - `SaveCoverage` writes.
  - Both go through [`AdminCoverageService`](../Services/AdminCoverageService.cs):
    - **R28:** Active Admin.
    - **R29:** the department exists and is active.
    - **R30:** the chosen person is an *eligible* Manager.
    - **R31:** choosing the current fallback again means "no change", so nothing is saved.
- **Save is ONE transaction** ([`AdminCoverageRepository.SaveAsync`](../Data/AdminCoverageRepository.cs#L235-L334)):
  1. `SELECT … FOR UPDATE` **locks the department row**, so two admins editing the same team wait for each other.
  2. It checks again that the new fallback is still eligible.
  3. It locks every **Pending** request of that department. This is the same lock that claiming and deciding use.
  4. **R32:** it works out the *re-route plan* in SQL (`ReroutePlanSql`): which pending requests change reviewer.
     - An unassigned request goes to the employee's own eligible manager, or else to the new fallback.
     - Decided requests, and requests that already have a valid reviewer, are **never touched**.
  5. `UPDATE departments SET fallback_manager_id = …`.
  6. It updates only `assigned_reviewer_id` of the moved requests. The **status stays Pending**.
  7. **R34 audit:** one `coverage.fallback_changed` event, plus one `routing.reassigned` per moved request.
  8. COMMIT.
- **Why this matters:** without re-routing, Ben's old requests would sit in the Admin queue even though Finance now has a manager. With it, the change is complete and **all-or-nothing**.
- Choosing **"No fallback"** does the reverse: the team's requests go back to the Admin queue.

#### Step 7a: Departments (create, rename, deactivate, reactivate)

**Do:** still on **Team Coverage**:
1. Click **New Department** (top right). Enter "Marketing" and the description "Brand and campaigns", then click **Save**.
2. Click **New Department** again and enter "finance" (lower case).
3. On the **Marketing** row click **Edit**, rename it to "Marketing & Sales", and click **Save**.
4. Click **Edit** on **Finance** and click **Deactivate**.
5. Click **Edit** on **Marketing & Sales**, click **Deactivate**, then click **Reactivate** in the **Inactive Departments** panel below.

**Expect**
1. "Marketing added. It has no fallback Manager yet, so it routes to the Admin queue until you assign one." The matrix now shows 4 teams, and Marketing is **Uncovered**. It is also in the Department list of the account form.
2. "A department called finance already exists." Names are unique **without regard to upper or lower case**.
3. The row shows the new name. The Audit Log says "Updated department Marketing & Sales (name)".
4. "Finance still has 1 active person and cannot be deactivated. Move them to another department or deactivate their accounts first."
5. Marketing & Sales moves to **Inactive Departments** and disappears from the account form. Reactivate brings it back as Uncovered.

**Behind the scenes (rule R60)**
- **Flow:** [`departments.js`](../wwwroot/js/departments.js) POSTs to `/Admin/CreateDepartment`, `/Admin/UpdateDepartment` or `/Admin/SetDepartmentStatus`. These go to [`AdminCoverageService`](../Services/AdminCoverageService.cs) and then to [`AdminCoverageRepository`](../Data/AdminCoverageRepository.cs).
- **Checks in the service:** Active Admin (R28); the name has 1-100 characters after extra spaces are removed; the description has at most 255; the name is not used by another department (409 if it is).
- **The database backs this up:** `departments.department_name` is `UNIQUE`. If two admins create the same name at the same moment, the second INSERT fails with a duplicate-key error, which the repository turns into the same friendly message.
- **Deactivate is one transaction:**
  1. Lock the department row.
  2. Count the **Active** people in it, of any role. If there are any, refuse (409). Otherwise their requests would have nowhere to go.
  3. `UPDATE departments SET is_active = FALSE, fallback_manager_id = NULL`. The fallback is cleared so the Manager's "fallback duty" (R19) does not keep blocking their own deactivation.
  4. Audit `coverage.department_deactivated` with before/after snapshots.
- **Nothing is deleted.** Old requests still point to the department, so reports and history keep working. Inactive departments are just hidden from the matrix and from the account form.

#### Step 7b: A Manager goes on leave ("Mark away")

**Do:** scroll to **Manager Availability**. Mark Dela Cruz shows **Available**, with his direct reports, "Fallback For 1 team" and his pending reviews. Click **Mark away**, read the popup, add the note "On leave until Jan 5", then click **Confirm**. Then click **Mark available** and confirm again.

**Expect**
- The popup "Mark Mark Dela Cruz as away" lists what will move, for example "N pending requests will wait in the Admin queue." and "Decided requests are not changed." Nothing is saved yet.
- "Mark Dela Cruz is marked away and will not get new requests. N pending requests were re-routed." His status chip turns **Away**. In the matrix, Finance becomes **Uncovered** ("marked away").
- While he is away, a new request from Ana goes **straight to the Admin queue** (Step 6, `ManagerEligible = false`).
- "Mark Dela Cruz is available for review again." His team's waiting requests move **back** to him.

**Behind the scenes (rule R61)**
- **Two calls, like coverage:** `PreviewAvailability` runs the whole change inside a transaction and then **rolls it back**, so the preview is exactly what Save would do. `SetAvailability` does the same and commits.
- **One transaction** in `AdminCoverageRepository.SetAvailabilityAsync`:
  1. Lock the Manager's `employees` row. Check that he is an active Manager and that the value really changes.
  2. Lock the related **Pending** requests: those assigned to him, plus unassigned or admin-claimed ones whose employee reports to him or whose department he covers.
  3. `UPDATE employees SET review_available = …`.
  4. Work out the new reviewer of each locked request with the same order as R5: the employee's eligible manager, else the department's eligible fallback, else the Admin queue (`NULL`). A request an admin has already **claimed** stays with that admin unless a Manager can take it back.
  5. Update `assigned_reviewer_id` of the requests that move. The **status stays Pending**; decided requests are never touched.
  6. Audit `coverage.manager_away` or `coverage.manager_available`, plus one `routing.reassigned` per moved request.
- **Why it matters:** before this, `review_available` could only be changed in the database. Requests could get stuck with a Manager who was on leave.

---

### Step 8: The Manager reviews

**Do:** log in as **Mark** (`mark.delacruz@roka.local`). You land on **/Manager**.
1. Approve Ana's leave with the remark "Enjoy".
2. Click **Reject** on an overtime and try to submit an empty reason. Then reject with "Not pre-approved".
3. Open **My Requests** (as Mark) and file an Undertime for yourself.
4. Back as **Ana**, open the Dashboard and view the request.

**Expect**
- "#LV-001 approved." / "#OT-001 rejected."
- An empty rejection reason is blocked ("Enter a nonblank rejection reason to continue."). The server also refuses it with "Enter a reason for the rejection."
- Mark's own request: "Undertime request #UT-00x submitted. It will be reviewed by an HR Admin or Super Admin." He has **no Approve button** for it.
- Ana's dashboard shows the request as Approved, with Mark's name, the date and his remarks. Her **Used** days went up; **Available** went down.
- If you approve Ben's split leave, **only the year it belongs to** is charged: Dec 29-31 uses 2026 credits, and Jan 1-2 uses 2027 credits.

**Behind the scenes**
- **Flow:** [`portal.js`](../wwwroot/js/portal.js) POSTs `/Manager/Decide`. Then [`ManagerController.Decide`](../Controllers/ManagerController.cs#L34-L39) calls [`RequestService.ReviewAsync`](../Services/RequestService.cs#L180-L229).
- **R7, in order:**
  1. The caller is a Manager.
  2. The caller is available for review.
  3. The request is **assigned to them**.
  4. It is not their own request.
  5. The requester is an **Employee**; Managers' requests go to an Admin.
  6. It is still Pending.
  7. A rejection needs remarks.
- **Approving a leave re-checks the credits** ([`RequestRepository.ApproveLeaveAsync`](../Data/RequestRepository.cs#L422-L460)), in one transaction:
  1. `SELECT entitlement + carryover + adjustment FROM employee_leave_balances … FOR UPDATE` **locks the balance row**.
  2. Adds up the days already Approved from that balance.
  3. If adding this request would go over the total: rollback, and the message "… does not have enough … credits left. The request stays Pending."
  4. Otherwise: `UPDATE leave_requests SET status = 'Approved', reviewed_by, reviewed_at, review_remarks WHERE id AND assigned_reviewer_id = @Me AND status = 'Pending'`.
  5. Audit `decision.approved`, then COMMIT.
  - **Why re-check?** Pending requests don't reserve credits. Two requests could each fit alone but not together. The lock makes two approvals on the same balance happen **one after the other**, never at the same moment.
- **Overtime and undertime decisions:** the same guarded `UPDATE … AND status = 'Pending'`. **R8:** 0 rows changed means someone else decided it a moment ago, so 409.
- **The "team" numbers on Mark's dashboard** (Team Size, On Leave Today, …) count employees whose `manager_id` is Mark. His *review list* is everything **assigned** to him, which also includes Finance requests because he is now Finance's fallback.

---

### Step 9: The Admin Review Queue (claim, then decide)

**Do**
1. As the **Super Admin (Rafael)**, open **Admin Review Queue**. Mark's undertime is listed.
2. Click **Claim & Review**, then **Approve**.
3. Still as Rafael, open **My Requests** and file an Overtime for yourself. Then go to the Review Queue: your own request is **not** in your list.
4. Log in as **Bianca** (`super.admin2@roka.local`), **Claim & Review** Rafael's request, and approve it.
5. Optional: log in as **Hana** (HR Admin) and file a request. Then show that Hana can't decide Mark's or Rafael's own requests where the rules forbid it, and that Hana's own request appears only for the Super Admins.

**Expect**
- The queue has two tabs besides "All": **Personal Requests** (filed by a Manager, HR Admin or Super Admin for themselves; labelled for example "Manager · Personal Request") and **Uncovered Teams** (an Employee whose team has no eligible Manager; labelled "Employee · Uncovered Dept"). The cards above count the same two groups.
- "#UT-001 claimed. You can review it now." Then "#UT-001 approved."
- Rafael's request: "Overtime request #OT-00x submitted. It will be reviewed by a Super Admin."
- **Request History** shows no review note for HR Admins and Super Admins (the submit message above already says who reviews it). A Manager's Request History still shows "Your own requests are reviewed by an HR Admin or Super Admin, not by another Manager."
- If Rafael tries to act on his own request: "You can't review your own request. Another administrator has to decide it."

**Behind the scenes**
- **Flow:** [`reviewqueue.js`](../wwwroot/js/reviewqueue.js) → `/Admin/Claim` and `/Admin/Decide` → [`AdminService`](../Services/AdminService.cs).
- **R11, who may decide what** ([`AdminService.IsInAdminScope`, lines 229-238](../Services/AdminService.cs#L229-L238)):

| Request filed by | Decided by |
|---|---|
| Employee (no manager or fallback), Manager | any HR Admin or Super Admin |
| HR Admin | Super Admins only |
| Super Admin | **another** Super Admin |
| (anyone) | **never yourself** |

  The same rule exists in SQL (`AdminRepository.AdminScopeSql`), so the lists only show what you may decide.
- **R12, claim first:** [`AdminRepository.ClaimAsync`](../Data/AdminRepository.cs#L274-L296) runs `UPDATE … SET assigned_reviewer_id = @Me WHERE id = @Id AND assigned_reviewer_id IS NULL AND status = 'Pending'`.
  - If two admins click Claim at the same moment, only **one** UPDATE changes a row. The other gets "… was claimed or reviewed by someone else a moment ago."
  - Writes the audit event `routing.claimed`.
- **R13, decide:** deciding before claiming gives "Claim this request before you decide it." The decision itself uses the **same** `ApproveLeaveAsync` / `DecideAsync` as the Manager, with the same credit re-check and the same audit events.
- **Why claim?** It shows other admins that someone is working on the request, so two admins don't review the same thing.

---

### Step 10: Leave Balances

**Do:** as the Super Admin, open **Leave Balances**.
1. Pick this year. Click **Edit** on Ana's Vacation Leave and set Adjustment **+2** with the reason "Overtime compensation". Save.
2. Try setting her entitlement to **0** when she already has Approved days. Try a Carryover of 10 on Vacation Leave, whose maximum is 5.
3. Pick **next year + 1** in the **Balance year** selector (top left). In the table panel, the **Create Missing Balances (N)** button sits at the right of the title "Leave Balances for 2028". It is active; click it.
4. Super Admin balances: still as **Rafael**, pick this year and search for **Bianca**. Click **Edit** on her Sick Leave and set Adjustment **+1** with the reason "Medical appointment". Then search for **Rafael**: your own rows are not there.
5. Log in as **Bianca** and open Leave Balances: Rafael's rows are listed, hers are not. Log in as **Hana** (HR Admin): neither Super Admin is listed, and neither is Hana herself.

**Expect**
- "Ana Reyes's Vacation Leave balance for 2026 is now 17 day(s) in total."
- Too low: "Ana Reyes has already used N day(s) of Vacation Leave in 2026. The new total (… days) cannot be lower than that."
- Carryover: "Vacation Leave allows at most 5 day(s) of carryover."
- "N balance(s) created for 2028 with each leave type's default entitlement."
- Bianca's Sick Leave total goes up by 1. The footnote under the table says "Your own balance is not listed here. Another Super Admin maintains it."
- If an HR Admin tries to change a Super Admin's balance anyway, for example with a hand-made request, the server refuses: "Only a Super Admin can change a Super Admin's leave balance."

**Behind the scenes:** [`AdminLeaveBalanceService`](../Services/AdminLeaveBalanceService.cs) and [`AdminLeaveBalanceRepository`](../Data/AdminLeaveBalanceRepository.cs).

| Rule | What it means |
|---|---|
| **R45** | Only an Active Admin |
| **R46** | Only this year and the next two (the past is closed history) |
| **R47** | Never your own balance. An HR Admin's balance can be changed only by a Super Admin. A Super Admin's balance can be changed only by **the other** Super Admin (the same idea as R11 for requests). An HR Admin sees only Employees and Managers. |
| **R48** | Whole days; entitlement 0-365; carryover up to the leave type's maximum |
| **R49** | Adjustments only where the leave type allows them ("Emergency Leave does not allow manual adjustments…") |
| **R50** | A reason is required. It is saved in the Audit Log. |
| **R51** | The new total can never be below the days already Approved |

- **Saving one balance is one transaction:**
  1. Lock the balance row (`FOR UPDATE`, the same lock a leave approval takes).
  2. Re-count the approved days (R51).
  3. Take a "before" snapshot.
  4. UPDATE.
  5. Take an "after" snapshot.
  6. Audit `balance.updated` with both snapshots and your reason. If nothing changed, nothing is saved.
- **Create Missing Balances:** `INSERT … SELECT` of every (active employee × active leave type) that has no row for that year yet. One `balance.created` audit event.

#### Step 10a: Year-end carryover (Apply Carryover)

**Do**
1. On the Admin **Dashboard**, look at the card **Carryover to Apply**. It shows "N Balance(s)" with the link "2026 → 2027 on Leave Balances". Click the link.
2. Leave Balances opens on **2027**. Click **Apply Carryover from 2026 (N)** and confirm in the popup.
3. Open Ana's 2027 Vacation Leave row.

**Expect**
- "Carryover applied: N balances for 2027 now carry the unused days of 2026."
- Ana's 2027 Vacation Leave now has a carryover equal to her unused 2026 days, **capped at 5** (Vacation's maximum). Sick and Emergency have a maximum of 0, so they never carry over.
- The card goes back to 0, and clicking again gives "Every 2027 carryover already matches the unused days of 2026. Nothing changed."
- The Audit Log shows one "Updated Vacation Leave balance 2027 of Ana Reyes (carryover)" per changed balance, with the reason "Carryover of unused 2026 days applied".

**Behind the scenes (rule R58):** `AdminLeaveBalanceService.ApplyCarryoverAsync` and then `AdminLeaveBalanceRepository.ApplyCarryoverAsync`.
- **When it can run:** the target year is this year, or **next year during December**. That is why it works on Dec 15, 2026 for 2027. Outside December the button explains why it is off.
- **The formula, in SQL:** new carryover = `LEAST(max_carryover_days, GREATEST(0, last year's total − last year's Approved and Pending days))`. Pending days count as used here, so a pending request that is approved later can't turn the carried days into a negative balance.
- **The same scope as editing (R47):** never your own balance; HR Admin and Super Admin balances only when a Super Admin runs it.
- **One transaction:**
  1. Lock the target year's balance rows (`FOR UPDATE`).
  2. Recompute the plan.
  3. Update `carryover_days` row by row, with before/after snapshots and a `balance.updated` audit event each.
  4. A row is skipped if lowering the carryover would put its total below the days already Approved (R51).
- **It is safe to run twice:** it only touches balances whose carryover differs from the computed value.

---

### Step 11: Reports and CSV export

**Do**
1. As the Super Admin, open **Reports**. Change the period, Department = Finance, Type = Leave, Status = Approved, then **Apply**. Switch the **Breakdown** between Department, Leave Type and Month. Click **Export CSV** and open the file.
2. As **Mark**, open **Team Report**.

**Expect**
- Tiles: total requests (approved / pending / rejected), Approved leave days, **Leave Allowance (₱)**, and Approved OT / UT hours.
- The CSV file is named like `roka-report-2026-12-01-to-2026-12-31.csv`.
- Mark sees **only his team**: his direct reports plus employees who have no manager in departments he covers. He sees no money columns.

**Behind the scenes:** [`ReportsService`](../Services/ReportsService.cs) and [`ReportsRepository`](../Data/ReportsRepository.cs).
- **R52 filters:**
  - The default period is this month, and a period can be at most 366 days.
  - Invalid values are reset, with a notice.
  - The filters are a GET form (`?from=&to=&…`), so a report can be bookmarked.
- **Where the data comes from:** the SQL reads the view **`v_request_overview`**, which puts all three request types into one list.
- **Leave Allowance** = `requested_days × wage_per_day_applied`. This is a generated column in `leave_requests` (Part D).
- **R53:** an HR Admin sees Employee and Manager requests; a Super Admin sees all.
- **R54:** a Manager's report is limited to their team and has **no wage or allowance** data.
- **R55, CSV:**
  - [`Services/CsvWriter.cs`](../Services/CsvWriter.cs) escapes commas and quotes.
  - It blocks **CSV formula injection**: a cell that starts with `= + - @` gets a leading `'`, so Excel won't run it as a formula.
  - At most 10,000 rows.
  - The headers `Cache-Control: no-store` stop the browser from caching the file.

---

### Step 12: Audit Log

**Do:** as the Super Admin, open **Audit Log**. Walk through the tabs (All, Decisions, Accounts, Coverage, Leave Credits). Search for "Finance", open one entry with **View**, then click **Export CSV**.

**Expect:** every action from Steps 2-11 is there, with who, when, what, before → after, and the reason. For example:
- "Assigned Mark Dela Cruz as fallback for Finance"
- one "Re-routed #… to Mark Dela Cruz" per moved request
- the approvals with their remarks
- the balance change with "Overtime compensation"

**Behind the scenes**
- **Writing:** every write action inserts its audit row **inside the same transaction** as the change ([`Data/AuditWriter.cs`](../Data/AuditWriter.cs)). So a change and its audit row are saved together or not at all.
- **Event names**, grouped by their prefix:

| Group | Events |
|---|---|
| `decision` | `decision.approved`, `decision.rejected` |
| `routing` | `routing.assigned`, `routing.claimed`, `routing.reassigned` |
| `coverage` | `coverage.fallback_changed`, `coverage.department_created`, `coverage.department_updated`, `coverage.department_activated`, `coverage.department_deactivated`, `coverage.manager_away`, `coverage.manager_available` |
| `account` / `role` | `account.created`, `account.updated`, `account.activated`, `account.deactivated`, `role.changed`, `account.password_changed`, `account.password_reset` |
| `leave_type` / `balance` | `leave_type.created`, `leave_type.updated`, `leave_type.activated`, `leave_type.deactivated`, `balance.updated`, `balance.created` |

- **R41, append-only:** the app only ever INSERTs into `audit_events`. It never UPDATEs or DELETEs.
- **R42, no credentials:** snapshots name their columns one by one, so password hashes are never selected. When the log is displayed, any JSON key that looks like `password`, `hash` or `token` is dropped as well.
- **R43, readable text:** `old_values` and `new_values` are stored as **JSON**. [`AdminAuditLogService`](../Services/AdminAuditLogService.cs) turns the event name plus the JSON into a sentence, and turns ids into names.
- **R44, export:** through the same safe `CsvWriter`.

---

### Step 13: Account lifecycle (deactivate, reset password, log out)

**Do:** as the Super Admin, on **Accounts & Profiles**:
1. Try to **deactivate Mark**.
2. **Reset Ben's password** to `Reset2026A`. Log in as Ben, who must change it again.
3. Log in as **Ana** in a second browser (or a private window). Then, as the Super Admin, **deactivate Ana**. Click any link in Ana's window, then try to log in as Ana again.
4. Try to edit your own account, or a Super Admin row (it shows a **Protected** badge).
5. Open the profile menu (top right): **Change password**, then **Log out**.
6. As Ben (an Employee), type `/Admin` into the address bar.

**Expect**
1. "Mark Dela Cruz still has 1 active direct report and cannot be deactivated. Move them to another manager first." If he had no reports, the message would be about his fallback duty for Finance or his pending reviews.
2. "Password reset for Ben Cruz. Give them the temporary password; they must change it at their next login."
3. "Ana Reyes was deactivated. Login and access are disabled." Ana's open window is sent to the login page on her **next click**, even though her cookie had not expired. Her login now gives "Your account is inactive. Contact your HR administrator."
4. Super Admin rows have no Edit button. The server also refuses: "You can't change your own account here. Ask another administrator."
5. After Log out you are on the login page.
6. You are sent back to your dashboard with **"Access denied. That page is only for HR Admin and Super Admin accounts, so you've been returned to your dashboard."**

**Behind the scenes**
- **R19, Manager load:** a Manager cannot be deactivated, demoted or moved to another department while they have:
  - active direct reports,
  - fallback duty for a department, or
  - pending requests assigned to them.
  - [`AdminAccountRepository.GetManagerLoadAsync`](../Data/AdminAccountRepository.cs#L200-L217) counts all three in one query. This rule means **no request is ever left without a reviewer**.
- **R20:** deactivation sets `user_accounts.account_status` **and** `employees.employment_status` to Inactive in one transaction. Login requires both to be Active.
- **R59, the session is re-checked on every page:** the cookie alone would stay valid for its whole lifetime. So [`Services/AccountSessionValidator.cs`](../Services/AccountSessionValidator.cs) is hooked into the cookie's `OnValidatePrincipal` event in `Program.cs`. On every request (static files excluded) it reads the user's row again. It signs the user out (`RejectPrincipal` + `SignOutAsync`) when:
  - the account or employee is no longer **Active**,
  - the role in the database differs from the role in the cookie (for example an Admin was demoted), or
  - a password reset happened after they logged in.

  So a deactivated or demoted person loses access **immediately**, not hours later.
- **R57, password reset:**
  - An HR Admin can reset Employee and Manager passwords; a Super Admin can reset anyone's, other Super Admins included. Nobody resets their own here.
  - The reset sets `must_change_password = TRUE`.
  - The audit event `account.password_reset` stores only the name.
- **R15:** Super Admin accounts are protected, and nobody can change their own role or status (no self-promotion).
- **Logout:** a POST form with an anti-forgery token. `SignOutAsync` deletes the cookie.
- **Wrong role:** `[Authorize(Roles = …)]` fails, and ASP.NET redirects to `/Account/AccessDenied`. [`AccountController.AccessDenied`](../Controllers/AccountController.cs#L171-L202) puts a friendly message in `TempData` and redirects to your own dashboard, which shows it as a toast.

---

## Part D: How the database is built, and why

### D.1 How it is created

The whole database comes from **one readable SQL file**, [`01_create_schema.sql`](../Database/01_create_schema.sql). It runs top to bottom:

1. `DROP DATABASE IF EXISTS roka_ems;` then `CREATE DATABASE … utf8mb4`. Every run gives a clean, known state. `utf8mb4` stores any character, including ñ and emoji.
2. Tables are created **in dependency order**, so every foreign key points to a table that already exists:

```
departments ─┐
leave_types ─┤
employees ───┼─ (needs departments, and itself for manager_id)
             │   then: ALTER TABLE departments ADD fallback_manager FK → employees
employee_leave_balances (needs employees + leave_types)
leave_requests ─── (needs employee_leave_balances)   overtime_requests   undertime_requests
user_accounts      leave_request_attachments (needs leave_requests)      audit_events
```

3. **The circular foreign key:** `departments.fallback_manager_id` points to `employees`, and `employees.department_id` points to `departments`. Neither table can be created first with both keys. So `departments` is created **without** that key, then `employees`, and then `ALTER TABLE departments ADD CONSTRAINT fk_departments_fallback_manager …` adds it.
4. **Two views** are created last (Section D.3).
5. Then [`02_seed_data.sql`](../Database/02_seed_data.sql) adds the starting rows.

### D.2 The tables (10) and the important design choices

| Table | One row = | Key points |
|---|---|---|
| `departments` | a team | `fallback_manager_id` reviews requests of employees who have no manager |
| `leave_types` | Vacation, Sick… | policy: entitlement, max carryover, whether adjustments are allowed, active |
| `employees` | a person | `manager_id` (points to itself), `access_role`, `wage_per_day`, `review_available` |
| `user_accounts` | a login | **separate** from `employees`; BCrypt hash, status, `must_change_password` |
| `employee_leave_balances` | employee × leave type × **year** | composite primary key `(employee_id, leave_type_id, balance_year)`; stores only entitlement + carryover + adjustment |
| `leave_requests` | one leave (one calendar year) | generated columns, wage snapshot, `linked_leave_request_id` for the Dec 31 split |
| `overtime_requests` / `undertime_requests` | a time span | `start_at`/`end_at` DATETIME |
| `leave_request_attachments` | one file's details | `ON DELETE CASCADE`; the file itself is on disk |
| `audit_events` | one action | append-only; `old_values` / `new_values` are **JSON** |

**Why each choice was made:**

1. **Used days are NOT stored, they are calculated.** A balance row stores only *what you were given* (entitlement + carryover + adjustment). *What you used* is the sum of your **Approved** leave requests, calculated by the view `v_employee_leave_balances`.
   - **Why:** a stored "used" counter can drift out of sync with the requests, for example after a bug or a failed update. A sum calculated from the requests themselves is always right. There is one source of truth.
2. **Generated columns.**
   - `requested_days = DATEDIFF(end_date, start_date) + 1`.
   - `leave_allowance = requested_days × wage_per_day_applied`.
   - MySQL calculates both, so the app can never save a wrong number of days or a wrong allowance.
3. **Wage snapshot.** `wage_per_day_applied` copies the employee's wage **at the moment they file**. **Why:** if the employee gets a raise next month, last month's leave allowance must not change. Historical records stay historical.
4. **A composite foreign key from leave to balance.** `leave_requests (employee_id, leave_type_id, balance_year)` **must** match an existing balance row. The database itself makes it impossible to file leave against a balance that doesn't exist.
5. **One row per calendar year (the Dec 31 split).** Credits are given per year. A leave from Dec 29 to Jan 2 uses 3 days of *this* year and 2 days of *next* year. Splitting it into two linked rows keeps every row inside exactly one balance year, so the sums in the view stay simple and correct.
6. **Three request tables instead of one.** Leave has dates, leave type and money. Overtime and undertime have DATETIMEs and minutes. A single table would need many columns that are empty for one type. The view `v_request_overview` joins them back together when a combined list is needed.
7. **`user_accounts` separate from `employees`.** An employee record (HR data, wage) can exist without a login. Login data (hash, status, must-change) is kept apart from HR data. The UNIQUE constraint on `employee_id` means at most one login per person.
8. **Attachments on disk, not in the database.** Files stay out of the database (BLOBs make backups slow and heavy). They are stored **outside `wwwroot`** with random GUID names, so they can only be downloaded through `AttachmentsController`, which checks who you are (R11).
9. **Audit log as JSON, append-only.** Different events have different fields; JSON stores any shape without one column per field. The app never updates or deletes audit rows, so the history can be trusted.
10. **Indexes for the queues.**
    - `ix_…_queue (status, assigned_reviewer_id)` makes "my pending requests" and "the Admin queue" fast.
    - `ix_…_employee_dates` makes "this employee's requests" fast.
11. **No triggers, no stored procedures, no CHECK constraints.** The database guarantees *structure*: primary keys, foreign keys, UNIQUE, NOT NULL. **Every business rule is in C# in `Services/`.**
    - **Why:** the rules can be read and changed in one place.
    - They return friendly messages instead of SQL errors.
    - They are tested with normal C# tools.
    - The database stays simple to explain and to rebuild.

### D.3 The two views

| View | What it gives | Used by |
|---|---|---|
| `v_employee_leave_balances` | per balance: `total_days` (= entitlement + carryover + adjustment), `used_days` (Approved), `pending_days` (Pending, for information only) | employee dashboard, My Requests, Team Report |
| `v_request_overview` | the 3 request tables as **one list** (`UNION ALL`), with requester, reviewer names, days or minutes | every list: dashboards, queues, history, reports, audit snapshots |

A view is a **saved SELECT**. It stores no data, so it is always up to date. It keeps the joins in one place instead of repeated in twenty queries.

### D.4 How concurrency is handled (two people at the same time)

| Situation | Protection |
|---|---|
| Two approvals using the same leave balance | `SELECT … FOR UPDATE` on the balance row in `ApproveLeaveAsync`: the second waits, then re-counts |
| An employee edits while the manager decides | every write has `WHERE status = 'Pending'`; 0 rows changed means 409 "already reviewed" (R8) |
| Two admins claim the same request | `WHERE assigned_reviewer_id IS NULL`: only one UPDATE succeeds |
| Coverage change while someone decides | the department row and that department's Pending requests are locked `FOR UPDATE` in one transaction |
| An HR balance edit during a leave approval | both lock the same balance row |

---

## Part E: Why Dapper instead of Pomelo + EF Core migrations

### E.1 What each one is

- **Dapper:** a small library that adds methods like `QueryAsync<T>(sql, params)` and `ExecuteAsync(sql, params)` to a normal database connection. **You write the SQL**; Dapper runs it with parameters, which makes it safe against SQL injection, and maps the result columns to C# properties. That is all it does. This project uses Dapper 2.1 with `MySqlConnector`.
- **Entity Framework Core (EF Core):** a full ORM. You describe the database as C# classes plus a `DbContext`, and write LINQ such as `db.Employees.Where(…)`; EF writes the SQL for you. It also tracks changes to objects and saves them with `SaveChanges()`.
  - **Migrations:** you change the C# classes, run `dotnet ef migrations add Name`, and EF *generates* a C# migration file and updates a model snapshot. `dotnet ef database update` then applies it.
  - **Pomelo.EntityFrameworkCore.MySql** is the community provider that lets EF Core talk to MySQL.

### E.2 Why Dapper was easier for this project

1. **The schema is one SQL file that anyone can read and run.** `01_create_schema.sql` *is* the database. With EF it would be spread over C# classes, Fluent API configuration and generated migration files, and you'd need the `dotnet-ef` tool to build it.
2. **What you read is what runs.** Each query is visible in the repository. When something is wrong, you copy the SQL into MySQL Workbench and run it. With EF you must first find out what SQL LINQ generated, through logging.
3. **This project uses MySQL features that EF migrations don't handle by themselves:**
   - **Views:** EF's documentation says that when an entity is mapped to a view, *EF assumes the view already exists and will not create it in a migration*. You'd still have to write the `CREATE VIEW` as raw SQL inside a migration. We have two important views.
   - **Generated columns** (`requested_days`, `leave_allowance`): these need extra Fluent API configuration in EF. In SQL they are one line each.
   - **`SELECT … FOR UPDATE` row locks**, `UNION ALL` re-route plans, guarded `UPDATE … WHERE status = 'Pending'`, and JSON audit columns. These are natural in SQL. In EF they mostly end up as raw SQL anyway.
4. **Version compatibility.** This project targets **.NET 10**. Pomelo's own README says it supports **EF Core 9.0 and earlier**, and points EF Core 10 users to a community fork (`Microting.EntityFrameworkCore.MySql`). Dapper and MySqlConnector have no such dependency on an EF version.
5. **Fewer moving parts to learn and explain.** Dapper adds no `DbContext` lifetime, change tracking, lazy loading, migration history table (`__EFMigrationsHistory`) or model snapshot conflicts when two teammates add migrations at the same time.
6. **Fast and predictable.** Dapper does almost nothing between your SQL and the database. Queries do exactly what they say.

### E.3 To be fair: what EF would give us

- **LINQ and compile-time checks.** A renamed column breaks the build instead of failing at runtime. With Dapper, a SQL typo only shows up when the query runs, which is why we tested every page.
- **Automatic migrations** keep the C# model and the database in step, and allow **upgrading** an existing database step by step. Our approach rebuilds from scratch (`DROP DATABASE`). That is fine for development, but a production system would need hand-written upgrade scripts.
- **Less repeated code** for simple create/read/update/delete screens.

**One-sentence answer for the panel:** *"Our rules and reports depend on MySQL views, generated columns and row locks, so we wanted to write and read the exact SQL. Dapper lets us do that with one plain schema script and no migration tooling, while still mapping the results to C# objects and using parameters against SQL injection."*

---

## Part F: Questions the panel may ask

**Where are the business rules enforced?**
In `Services/`, in plain C#. Each rule has an R-number and is checked *before* the repository is called. The database only guarantees structure (keys, UNIQUE, NOT NULL).

**Why not use triggers or CHECK constraints?**
One place for all rules: readable, testable, with friendly messages. The database stays simple.

**What stops a user from approving their own request, or someone else's?**
- The controller takes the user id from the encrypted login cookie, never from the form.
- The service checks the request is assigned to you (R7) and is not your own (R7, R11).
- The SQL repeats the check: `WHERE assigned_reviewer_id = @Me AND status = 'Pending'`.

**What if two managers or admins act at the same time?**
- Guarded UPDATEs: 0 rows changed means 409 "already reviewed" (R8).
- `FOR UPDATE` row locks on balances and on coverage changes.
- Claims succeed for only one admin.
- See D.4.

**Why are leave credits re-checked at approval?**
Pending requests don't reserve days. Several pending requests could together exceed the balance, so the final check happens at approval, under a row lock.

**Why split leave at Dec 31?**
Credits are given per calendar year. Each piece must be charged to its own year's balance, and each row belongs to exactly one balance (composite foreign key).

**What happens to requests when a team's fallback manager changes?**
They are re-routed in the same transaction (R32), and only `assigned_reviewer_id` changes. Decided requests and requests that already have a valid reviewer are untouched. Everything is audited (R34).

**Why can't a Manager with reports be deactivated?**
R19. Their requests would have no reviewer. Move the reports and the fallback duty first.

**How are passwords stored?**
As BCrypt hashes with work factor 11 (`PasswordPolicy.Hash`). The password itself is never stored or written to the audit log. New or reset accounts must change their password at the next login (R56, R57).

**How are uploaded files kept safe?**
- Type and size limits.
- **Magic-byte checks**, so a renamed `.exe` is refused.
- Random GUID names, stored outside `wwwroot`.
- Downloads only through a controller that checks who you are (R11), with the headers `nosniff` and `no-store`.

**What is the anti-forgery token?**
A hidden secret value on every page. POST actions require it, so another website can't make your browser submit actions for you (CSRF).

**How is SQL injection prevented?**
Every value is passed to Dapper as a parameter (`@EmployeeId`), never concatenated into the SQL text. The only dynamic parts (table names) come from fixed lists in the code, never from user input.

**What is the CSV formula-injection protection?**
A cell that starts with `=`, `+`, `-` or `@` gets a leading `'`, so Excel shows it as text instead of running it as a formula.

**What happens when a Manager goes on leave?**
An Admin marks them **away** on Team Coverage (R61). New requests skip them (R5 only picks *eligible* Managers), and their waiting requests are re-routed in one transaction, to the department's fallback or the Admin queue. Marking them available again moves their team's requests back.

**Can a deactivated user keep working until their cookie expires?**
No. R59 re-reads the account on every request and signs them out as soon as they are inactive, their role changed, or their password was reset.

**Who maintains a Super Admin's leave balance?**
The other Super Admin (R47). Nobody can edit their own balance, so Rafael edits Bianca's and Bianca edits Rafael's. HR Admins only see Employees and Managers. It mirrors R11, where a Super Admin's own request is decided by the other Super Admin.

**How does carryover work?**
R58: in December, an Admin clicks **Apply Carryover**. Each balance of the new year gets `min(unused days of last year, the leave type's maximum)`. It is audited per balance and is safe to run again.

**Why can't a department with people in it be deactivated?**
R60. Their requests and reports would point to a team that no longer exists in the lists. Move or deactivate the people first. Departments are never deleted, so history stays intact.

**Is there anything you would improve?**
Be honest. Some ideas:
- Automated tests for the new R58-R61 pages (the existing Playwright tests cover the older flows).
- Email notifications when a request is assigned or decided.
- A scheduled job that applies the carryover automatically on Jan 1, instead of an Admin clicking the button.

---

## Appendix: Every business rule (R-number) and where it lives

| Rules | Topic | File |
|---|---|---|
| R1-R10 | Filing, editing, deleting, Manager review, attachments | [`Services/RequestService.cs`](../Services/RequestService.cs), [`Services/AttachmentService.cs`](../Services/AttachmentService.cs) |
| R10-R13, R27 | Admin claim and decide, Review Queue (R11 = who decides what) | [`Services/AdminService.cs`](../Services/AdminService.cs) |
| R11 (files) | Who may open an attachment | [`Services/AttachmentService.cs`](../Services/AttachmentService.cs) |
| R14-R20, R57 | Accounts: permissions, fields, reporting line, unique email, manager load, status, password reset | [`Services/AdminAccountService.cs`](../Services/AdminAccountService.cs) |
| R21-R26 | Leave Configuration | [`Services/AdminLeaveConfigService.cs`](../Services/AdminLeaveConfigService.cs) |
| R28-R34 | Team Coverage and re-routing | [`Services/AdminCoverageService.cs`](../Services/AdminCoverageService.cs) |
| R35-R39 | Admin's and Manager's own requests | [`Services/AdminMyRequestsService.cs`](../Services/AdminMyRequestsService.cs) |
| R40-R44 | Audit Log | [`Services/AdminAuditLogService.cs`](../Services/AdminAuditLogService.cs) |
| R45-R51 | Leave Balances | [`Services/AdminLeaveBalanceService.cs`](../Services/AdminLeaveBalanceService.cs) |
| R52-R55 | Reports and CSV | [`Services/ReportsService.cs`](../Services/ReportsService.cs) |
| R56 | Forced password change | [`Services/MustChangePasswordFilter.cs`](../Services/MustChangePasswordFilter.cs) |
| R58 | Year-end carryover (Apply Carryover) | [`Services/AdminLeaveBalanceService.cs`](../Services/AdminLeaveBalanceService.cs) |
| R59 | Session re-checked on every request (sign-out after deactivation, role change or password reset) | [`Services/AccountSessionValidator.cs`](../Services/AccountSessionValidator.cs) |
| R60 | Departments: create, rename, deactivate, reactivate | [`Services/AdminCoverageService.cs`](../Services/AdminCoverageService.cs) |
| R61 | Manager availability (Mark away / available) and re-routing | [`Services/AdminCoverageService.cs`](../Services/AdminCoverageService.cs) |

The rule list at the top of each service file is the best summary to read the night before.
