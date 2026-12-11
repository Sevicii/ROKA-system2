namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// The ONE definition of an "eligible Manager" (workflow section 10), as SQL text.
    ///
    /// A Manager can review requests only when
    ///   - the access role is Manager,
    ///   - the employee record AND the login account are Active, and
    ///   - review_available = TRUE (the Manager has not been marked away).
    /// Being offline alone does not make a Manager unavailable.
    ///
    /// The Team Coverage page and the Admin dashboard both use these, so a team is never "Covered"
    /// on one page and "Uncovered" on the other. The arguments are table aliases written by the
    /// repositories (never user input).
    /// </summary>
    public static class CoverageSql
    {
        /// <summary>A true / false condition: this employee is an eligible reviewer.</summary>
        public static string EligibleManager(string employee, string account) =>
            $"({employee}.access_role = 'Manager' AND {employee}.employment_status = 'Active' " +
            $"AND {account}.account_status = 'Active' AND {employee}.review_available = TRUE)";

        /// <summary>
        /// A true / false condition: this employee is on the team of the Manager in @ManagerId.
        /// Team = Employees who report to the Manager directly, plus Employees with no manager in a
        /// department where the Manager is the fallback reviewer (the same people the Manager reviews).
        /// </summary>
        public static string TeamMember(string employee, string department) =>
            $"({employee}.access_role = 'Employee' AND ({employee}.manager_id = @ManagerId " +
            $"OR ({employee}.manager_id IS NULL AND {department}.fallback_manager_id = @ManagerId)))";

        /// <summary>
        /// Why a configured fallback manager is NOT eligible: 'not a Manager', 'inactive' or 'away'.
        /// NULL when nobody is configured or when the configured manager is eligible.
        /// </summary>
        public static string FallbackIssue(string employee, string account) =>
            $"CASE WHEN {employee}.employee_id IS NULL THEN NULL " +
            $"WHEN {employee}.access_role <> 'Manager' THEN 'not a Manager' " +
            $"WHEN {employee}.employment_status <> 'Active' OR COALESCE({account}.account_status, '') <> 'Active' THEN 'inactive' " +
            $"WHEN {employee}.review_available = FALSE THEN 'away' " +
            "ELSE NULL END";
    }
}
