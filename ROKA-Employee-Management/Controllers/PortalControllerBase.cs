using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models.Entities;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Controllers;

public abstract class PortalControllerBase(ApplicationDbContext db, IWebHostEnvironment environment,
    IConfiguration configuration) : Controller
{
    protected ApplicationDbContext Db => db;
    protected Employee Actor { get; private set; } = null!;
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var id = PortalIdentity.EmployeeId(HttpContext, environment, configuration);
        var person = id.HasValue ? await db.Employees.Include(e => e.UserAccount)
            .FirstOrDefaultAsync(e => e.EmployeeId == id) : null;
        if (person == null || person.EmploymentStatus != RecordStatus.Active ||
            person.UserAccount?.AccountStatus != RecordStatus.Active)
        {
            context.Result = RedirectToAction("Login", "Account");
            return;
        }
        Actor = person;
        ViewData["EmployeeName"] = person.FullName;
        ViewData["EmployeeEmail"] = person.Email;
        ViewData["CanManage"] = person.AccessRole == AccessRole.Manager;
        await next();
    }
}
