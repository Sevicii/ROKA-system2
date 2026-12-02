using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace ROKA_Employee_Management.Controllers
{
    /// <summary>Shared by every employee page: "who is signed in?".</summary>
    public abstract class EmployeeControllerBase : Controller
    {
        private readonly IConfiguration _config;
        private readonly IWebHostEnvironment _env;

        protected EmployeeControllerBase(IConfiguration config, IWebHostEnvironment env)
        {
            _config = config;
            _env = env;
        }

        /// <summary>
        /// Once AccountController signs users in with cookie authentication, put the employee's Id
        /// in a ClaimTypes.NameIdentifier claim and this just works. While developing (no login yet)
        /// it falls back to "Dev:EmployeeId" from appsettings.json. In production an
        /// unauthenticated visitor is sent to the login page.
        /// </summary>
        protected bool TryGetEmployeeId(out int employeeId)
        {
            if (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out employeeId))
                return true;

            if (_env.IsDevelopment())
            {
                employeeId = _config.GetValue("Dev:EmployeeId", 1);
                return true;
            }

            employeeId = 0;
            return false;
        }
    }
}
