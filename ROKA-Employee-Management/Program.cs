using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

// Database: MySQL 8.0.16+. Create the schema with Database/roka_schema_mysql.sql
// (EF Core migrations are not used). Keep the real connection string, including
// the password, out of source control, e.g.:
//   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Port=3306;Database=roka_employee_management;User=roka_app;Password=..."
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

builder.Services.AddDbContext<AppDbContext>(options =>
    // Retries transient failures such as a lost connection. Code that opens its own
    // transaction must run it through db.Database.CreateExecutionStrategy().
    options.UseMySQL(connectionString, mysql => mysql.EnableRetryOnFailure()));

builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IMyRequestService, MyRequestService>();

var app = builder.Build();

// DEVELOPMENT ONLY: add demo data when the database is empty.
if (app.Environment.IsDevelopment())
{
    var logger = app.Services.GetRequiredService<ILogger<Program>>();
    try
    {
        await DbSeeder.SeedAsync(connectionString);
    }
    catch (Exception ex)
    {
        if (DatabaseRuleErrors.TryGetMessage(ex, out var rule))
            logger.LogError("Demo data was rejected by a database rule: {Rule}", rule);
        else
            logger.LogError(ex, "Could not seed the database. Create it first with Database/roka_schema_mysql.sql.");
    }
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}")
    .WithStaticAssets();

app.Run();
