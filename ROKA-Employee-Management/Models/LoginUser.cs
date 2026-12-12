namespace ROKA_Employee_Management.Models
{
    public class LoginUser
    {
        public int EmployeeId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string AccessRole { get; set; } = string.Empty;
        public string EmploymentStatus { get; set; } = string.Empty;
        public string AccountStatus { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;

        /// <summary>user_accounts.must_change_password: set when an admin created the account or reset its password.</summary>
        public bool MustChangePassword { get; set; }
    }
}
