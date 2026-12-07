using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

// Lab workflow: configure DefaultConnection, then run Update-Database.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    // Retries transient failures such as a lost connection. Code that opens its own
    // transaction must run it through db.Database.CreateExecutionStrategy().
    options.UseMySql(connectionString, ServerVersion.AutoDetect(connectionString),
        mysql => mysql.EnableRetryOnFailure()));

builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IMyRequestService, MyRequestService>();
builder.Services.AddScoped<RequestSubmissionService>();
builder.Services.AddScoped<ManagerReviewService>();

var app = builder.Build();

// DEVELOPMENT ONLY: add demo data when the database is empty.
if (app.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Dev:SeedDemoData"))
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
            logger.LogError(ex, "Could not seed the database. Run Update-Database first.");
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
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
