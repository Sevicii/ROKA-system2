# Login Flow: Code Walkthrough

How a user logs in, fails to log in (invalid credentials or an inactive account), and logs out, with the code for each step and where to find it.

Links are relative to this `Documents/` folder. Line numbers match the code as of 10 December 2026, so they may shift as the files change.

**Contents**
- [Part A: The shared start (all cases)](#part-a-the-shared-start-all-cases)
- [Part B: Invalid credentials](#part-b-invalid-credentials)
- [Part C: Account inactive](#part-c-account-inactive)
- [Part D: Successful login](#part-d-successful-login)
- [Part E: Log out](#part-e-log-out)
- [Summary](#summary-which-line-decides-each-outcome)
- [Demo accounts for testing](#demo-accounts-for-testing)

---

## Part A: The shared start (all cases)

### Step 1: The user fills in the login form
📄 [Views/Account/Login.cshtml:35-36](../Views/Account/Login.cshtml#L35-L36)
```html
<form id="login-form" class="login-form" data-testid="login-form"
      asp-controller="Account" asp-action="Login" method="post" novalidate>
```
The email, password and "Remember me" inputs are on lines 47, 68 and 99 of the same file. Clicking **LOG IN** posts the form to `POST /Account/Login`.

### Step 2: The form values become a `LoginViewModel`
📄 [Models/LoginViewModel.cs:7-18](../Models/LoginViewModel.cs#L7-L18)
```csharp
[Required(ErrorMessage = "Email is required.")]
[EmailAddress(ErrorMessage = "Enter a valid email address.")]
public string Email { get; set; } = string.Empty;

[Required(ErrorMessage = "Password is required.")]
public string Password { get; set; } = string.Empty;

public bool RememberMe { get; set; }
```

### Step 3: The controller receives it and checks the form is filled in
📄 [Controllers/AccountController.cs:31-36](../Controllers/AccountController.cs#L31-L36)
```csharp
[HttpPost]
[ValidateAntiForgeryToken]
public async Task<IActionResult> Login(LoginViewModel model)
{
    if (!ModelState.IsValid)
        return LoginFailed(model, null);
```
If the email is empty or doesn't look like an email, the page returns with the field error and the database is never touched.

### Step 4: Look the user up in the database (Dapper)
📄 [Controllers/AccountController.cs:39](../Controllers/AccountController.cs#L39)
```csharp
var user = await _users.FindByEmailAsync(model.Email);
```
That calls 📄 [Data/UserRepository.cs:33-55](../Data/UserRepository.cs#L33-L55):
```csharp
public async Task<LoginUser?> FindByEmailAsync(string email)
{
    const string sql = @"
        SELECT e.employee_id                            AS EmployeeId,
               CONCAT(e.first_name, ' ', e.last_name)   AS FullName,
               ua.login_email                           AS Email,
               e.access_role                            AS AccessRole,
               e.employment_status                      AS EmploymentStatus,
               ua.account_status                        AS AccountStatus,
               ua.password_hash                         AS PasswordHash
          FROM user_accounts ua
          JOIN employees e ON e.employee_id = ua.employee_id
         WHERE ua.login_email = @Email";

    using var connection = new MySqlConnection(_connectionString);

    return await connection.QuerySingleOrDefaultAsync<LoginUser>(sql, new { Email = email.Trim() });
}
```
- **Found:** Dapper copies each column into the property with the same name in 📄 [Models/LoginUser.cs:3-12](../Models/LoginUser.cs#L3-L12):
  ```csharp
  public class LoginUser
  {
      public int EmployeeId { get; set; }
      public string FullName { get; set; } = string.Empty;
      public string Email { get; set; } = string.Empty;
      public string AccessRole { get; set; } = string.Empty;
      public string EmploymentStatus { get; set; } = string.Empty;
      public string AccountStatus { get; set; } = string.Empty;
      public string PasswordHash { get; set; } = string.Empty;
  }
  ```
- **Not found:** the method returns `null`.

---

## Part B: Invalid credentials

### Step 5: Check the password
📄 [Controllers/AccountController.cs:44-45](../Controllers/AccountController.cs#L44-L45)
```csharp
if (user == null || !PasswordPolicy.Verify(model.Password, user.PasswordHash))
    return LoginFailed(model, "Invalid email or password.");
```
- `user == null` means the email doesn't exist.
- `!PasswordPolicy.Verify(...)` means the password is wrong. That check is in 📄 [Services/PasswordPolicy.cs](../Services/PasswordPolicy.cs), shared with the Change Password page and the admin password reset:
```csharp
public static bool Verify(string password, string passwordHash)
{
    try
    {
        return BCrypt.Net.BCrypt.Verify(password, passwordHash);
    }
    catch (BCrypt.Net.SaltParseException)
    {
        return false;
    }
}
```
Both causes show the same message on purpose. Otherwise someone could use the form to test which emails have accounts.

### Step 6: Show the form again with the error
📄 [Controllers/AccountController.cs:104-111](../Controllers/AccountController.cs#L104-L111)
```csharp
private IActionResult LoginFailed(LoginViewModel model, string? error)
{
    if (error != null)
        ModelState.AddModelError(string.Empty, error);

    model.Password = string.Empty;
    return View(model);
}
```

### Step 7: The page displays the message
📄 [Views/Account/Login.cshtml:8](../Views/Account/Login.cshtml#L8) reads the error:
```csharp
var formError = ViewData.ModelState[string.Empty]?.Errors.FirstOrDefault()?.ErrorMessage;
```
📄 [Views/Account/Login.cshtml:39-40](../Views/Account/Login.cshtml#L39-L40) shows it in the red box:
```html
<p id="login-form-error" class="login-form-error" data-testid="login-form-error"
   role="alert" hidden="@(formError == null)">@formError</p>
```
**Result:** "Invalid email or password." No cookie is created, so the user stays logged out.

---

## Part C: Account inactive

Steps 1–4 are the same, and step 5 passes because the password is correct.

### Step 6: Check both statuses
📄 [Controllers/AccountController.cs:48-49](../Controllers/AccountController.cs#L48-L49)
```csharp
if (user.EmploymentStatus != "Active" || user.AccountStatus != "Active")
    return LoginFailed(model, "Your account is inactive. Contact your HR administrator.");
```
- For a deactivated account both values are `"Inactive"`, so this check fails.
- The seed script creates no inactive account. To get one, deactivate an account on **Accounts & Profiles**: `AdminAccountRepository.SetActiveAsync` sets `user_accounts.account_status` **and** `employees.employment_status` to `'Inactive'` in one transaction.

### Step 7: Same as Part B, steps 6–7
`LoginFailed` (line 104) clears the password and the red box (Login.cshtml:39-40) shows **"Your account is inactive. Contact your HR administrator."** No cookie is created.

> The password is checked **before** the status. So an inactive user who types the wrong password sees "Invalid email or password." The "inactive" message only appears for someone who knows the correct password.

---

## Part D: Successful login

Steps 1–4 are the same, step 5 passes (correct password) and step 6 passes (both statuses `Active`).

### Step 7: Check the role has a dashboard
📄 [Controllers/AccountController.cs:52-53](../Controllers/AccountController.cs#L52-L53)
```csharp
if (user.AccessRole != "Employee" && user.AccessRole != "Manager")
    return LoginFailed(model, "There is no dashboard for your role yet.");
```

### Step 8: Create the login cookie
📄 [Controllers/AccountController.cs:57-70](../Controllers/AccountController.cs#L57-L70)
```csharp
var claims = new List<Claim>
{
    new(ClaimTypes.NameIdentifier, user.EmployeeId.ToString()),
    new(ClaimTypes.Name, user.FullName),
    new(ClaimTypes.Email, user.Email),
    new(ClaimTypes.Role, user.AccessRole)
};
var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

await HttpContext.SignInAsync(
    CookieAuthenticationDefaults.AuthenticationScheme,
    new ClaimsPrincipal(identity),
    new AuthenticationProperties { IsPersistent = model.RememberMe });
```
`IsPersistent = model.RememberMe`: with "Remember me" ticked, the cookie survives closing the browser. Otherwise it's deleted when the browser closes.

The cookie system is set up in 📄 [Program.cs:15-21](../Program.cs#L15-L21):
```csharp
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
    });
```

### Step 9: Redirect to the right dashboard
📄 [Controllers/AccountController.cs:73](../Controllers/AccountController.cs#L73)
```csharp
return RedirectToDashboard(user.AccessRole);
```
That calls 📄 [Controllers/AccountController.cs:131-141](../Controllers/AccountController.cs#L131-L141):
```csharp
private IActionResult RedirectToDashboard(string? role = null)
{
    role ??= User.FindFirstValue(ClaimTypes.Role);

    return role switch
    {
        "Manager" => RedirectToAction("Index", "Manager"),
        "Employee" => RedirectToAction("Index", "Dashboard"),
        _ => RedirectToAction("Login", "Account")
    };
}
```

### Step 10: The dashboard reads the cookie and opens
On every request, 📄 [Program.cs:36-37](../Program.cs#L36-L37) turns the cookie back into `User` and then checks permission:
```csharp
app.UseAuthentication(); // who is this? (reads the login cookie)
app.UseAuthorization();  // are they allowed to open this page?
```
- **Employee:** 📄 [Controllers/DashboardController.cs:9](../Controllers/DashboardController.cs#L9) and [line 17](../Controllers/DashboardController.cs#L17):
  ```csharp
  [Authorize(Roles = "Employee")]
  ...
  return View("Dashboard", new DashboardViewModel());
  ```
- **Manager:** 📄 [Controllers/ManagerController.cs:8](../Controllers/ManagerController.cs#L8) and [line 23](../Controllers/ManagerController.cs#L23):
  ```csharp
  [Authorize(Roles = "Manager")]
  ...
  return View("Index", new ManagerPageModel { Type = type, CanReview = true });
  ```
- **Profile menu:** the name and email come from the cookie, 📄 [Views/Shared/_DashboardLayout.cshtml:9-10](../Views/Shared/_DashboardLayout.cshtml#L9-L10):
  ```csharp
  var employeeName = User.Identity?.Name ?? "Employee";
  var employeeEmail = User.FindFirst(ClaimTypes.Email)?.Value ?? string.Empty;
  ```

What `[Authorize]` does:
- **Not logged in:** redirected to `/Account/Login`.
- **Wrong role** (e.g. an Employee opening `/Manager`): sent to `/Account/AccessDenied`, which redirects back to their own dashboard ([AccountController.cs:89-92](../Controllers/AccountController.cs#L89-L92)).

---

## Part E: Log out

The button lives in 📄 [Views/Shared/_DashboardLayout.cshtml:116-117](../Views/Shared/_DashboardLayout.cshtml#L116-L117):
```html
<form id="dash-logout-form" class="dash-logout-form" method="post"
      asp-controller="Account" asp-action="Logout">
```
It posts to 📄 [Controllers/AccountController.cs:77-84](../Controllers/AccountController.cs#L77-L84):
```csharp
[HttpPost]
[ValidateAntiForgeryToken]
public async Task<IActionResult> Logout()
{
    await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return RedirectToAction("Login", "Account");
}
```
`SignOutAsync` deletes the cookie, so `[Authorize]` pages now send the user back to the login page.

---

## Part F: Change Password and the forced first-login change

Every role (Employee, Manager, HR Admin, Super Admin) can change their own password from **Change password** in the profile menu (`_DashboardLayout` / `_AdminLayout`). It opens 📄 [Views/Account/ChangePassword.cshtml](../Views/Account/ChangePassword.cshtml), a standalone page with the same card as Sign In.

### When the change is forced
`user_accounts.must_change_password` is set to TRUE when:
- an HR Admin or Super Admin **creates** the account (`AdminAccountRepository.CreateAccountAsync`), or
- an administrator **resets** the password on Accounts & Profiles (`AdminAccountService.ResetPasswordAsync`, rule R57: HR Admin may reset Employee and Manager accounts; Super Admin may reset every role, including HR Admins and other Super Admins; nobody resets their own password there).

At login (Part D, step 8) the controller adds the claim `roka:must_change_password` to the cookie and redirects to `/Account/ChangePassword` instead of the dashboard. While that claim is present, 📄 [Services/MustChangePasswordFilter.cs](../Services/MustChangePasswordFilter.cs) (registered for every controller in `Program.cs`) sends any other page back to Change Password, and AJAX calls get a 403. Only Change Password, Log out, Login and Access Denied stay open.

### Saving the new password (rule R56)
`POST /Account/ChangePassword` checks, in order:
1. The employee record and the login are both Active.
2. The current (or temporary) password matches the stored hash.
3. The new password follows `PasswordPolicy.Validate` (8–64 characters, at least one letter and one number).
4. The confirmation matches, and the new password differs from the current one.

Then `UserRepository.ChangeOwnPasswordAsync` saves the new hash, sets `must_change_password = FALSE` and `password_changed_at = NOW()`, and writes the audit event `account.password_changed` in one transaction. The cookie is issued again without the forced-change claim (keeping "Remember me"), and the user lands on their dashboard with the notice "Your password was changed."

---

## Summary: which line decides each outcome

| Outcome | Deciding code | Location |
|---|---|---|
| Form not filled in | `if (!ModelState.IsValid)` | [AccountController.cs:35](../Controllers/AccountController.cs#L35) |
| Invalid email or password | `if (user == null \|\| !PasswordPolicy.Verify(...))` | [AccountController.cs:44](../Controllers/AccountController.cs#L44) |
| Account inactive | `if (user.EmploymentStatus != "Active" \|\| user.AccountStatus != "Active")` | [AccountController.cs:48](../Controllers/AccountController.cs#L48) |
| Role has no dashboard | `if (user.AccessRole != "Employee" && ...)` | [AccountController.cs:52](../Controllers/AccountController.cs#L52) |
| Logged in | `HttpContext.SignInAsync(...)` | [AccountController.cs:66](../Controllers/AccountController.cs#L66) |
| Logged out | `HttpContext.SignOutAsync(...)` | [AccountController.cs:82](../Controllers/AccountController.cs#L82) |
| Must change password first | `if (user.MustChangePassword) return RedirectToAction(nameof(ChangePassword));` | [AccountController.cs](../Controllers/AccountController.cs) |
| Any page while a change is required | `MustChangePasswordFilter.OnActionExecuting` | [Services/MustChangePasswordFilter.cs](../Services/MustChangePasswordFilter.cs) |

---

## Demo accounts for testing

Created by [Database/02_seed_data.sql](../Database/02_seed_data.sql). Development only.
Employees (and an inactive account) are created during the demo, see [Demo-and-Study-Guide.md](Demo-and-Study-Guide.md).

| Email | Password | Result |
|---|---|---|
| `super.admin@roka.local` | `Password123!` | Logged in → `/Admin` |
| `super.admin2@roka.local` | `Password123!` | Logged in → `/Admin` |
| `mark.delacruz@roka.local` | `Password123!` | Logged in → `/Manager` |
| `super.admin@roka.local` | `wrongpass` | "Invalid email or password." |
| `nobody@roka.local` | anything | "Invalid email or password." |
| an account deactivated on the Accounts page | its password | "Your account is inactive. Contact your HR administrator." |
| an account deactivated on the Accounts page | a wrong password | "Invalid email or password." (the password is checked first) |
