namespace ROKA_Employee_Management.Models
{
    /// <summary>The Change Password page (/Account/ChangePassword), used by every role.</summary>
    public class ChangePasswordViewModel
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
        public string ConfirmPassword { get; set; } = string.Empty;

        /// <summary>True when the user must change the password before using anything else
        /// (new account, or an administrator reset it). Display only; the login cookie decides.</summary>
        public bool IsForced { get; set; }
    }
}
