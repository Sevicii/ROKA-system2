using Microsoft.AspNetCore.Authentication.Cookies;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// MustChangePasswordFilter: a user who must change their password (new account or admin reset)
// can only open the Change Password page until they do (see Services/MustChangePasswordFilter.cs).
builder.Services.AddControllersWithViews(options => options.Filters.Add<MustChangePasswordFilter>());

// Database (Dapper): UserRepository holds the SQL for the login page.
// It reads ConnectionStrings:DefaultConnection itself (see Data/UserRepository.cs).
builder.Services.AddScoped<UserRepository>();

// Requests (Leave / Overtime / Undertime):
//   RequestService    = the rules (R1-R8), called by the controllers
//   RequestRepository = the SQL, called only by RequestService
builder.Services.AddScoped<RequestRepository>();
builder.Services.AddScoped<RequestService>();
builder.Services.AddScoped<AdminRepository>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<AdminAccountRepository>();
builder.Services.AddScoped<AdminAccountService>();
builder.Services.AddScoped<AdminLeaveConfigRepository>();
builder.Services.AddScoped<AdminLeaveConfigService>();
builder.Services.AddScoped<AdminCoverageRepository>();
builder.Services.AddScoped<AdminCoverageService>();
builder.Services.AddScoped<AdminMyRequestsService>();
builder.Services.AddScoped<AuditLogRepository>();
builder.Services.AddScoped<AdminAuditLogService>();
builder.Services.AddScoped<AdminLeaveBalanceRepository>();
builder.Services.AddScoped<AdminLeaveBalanceService>();
builder.Services.AddScoped<ReportsRepository>();
builder.Services.AddScoped<ReportsService>();
builder.Services.AddScoped<AttachmentRepository>();
builder.Services.AddScoped<AttachmentService>();

// Login cookie: after a successful login, AccountController stores who the user
// is (id, name, email, role) in an encrypted cookie. [Authorize] pages read it.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";               // not logged in -> go here
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied"; // wrong role -> go here

        // R59: on every page request the cookie is compared with the database, so a user who was deactivated,
        // changed role or had their password reset is signed out at once (Services/AccountSessionValidator.cs).
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = AccountSessionValidator.ValidateAsync
        };
    });

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthentication(); // who is this? (reads the login cookie)
app.UseAuthorization();  // are they allowed to open this page?

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
