using MySql.Data.MySqlClient;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// Turns a rule rejected by the database (trigger SIGNAL or CHECK constraint)
    /// into a message that is safe to show. Other database errors are not
    /// translated and should be handled as server errors.
    /// </summary>
    public static class DatabaseRuleErrors
    {
        private const int SignalError = 1644;       // SIGNAL SQLSTATE '45000' from a trigger
        private const int CheckViolation = 3819;    // CHECK constraint violated

        public static bool TryGetMessage(Exception exception, out string message)
        {
            for (var e = exception; e != null; e = e.InnerException)
            {
                if (e is MySqlException mysql)
                {
                    if (mysql.Number == SignalError)
                    {
                        message = mysql.Message;
                        return true;
                    }
                    if (mysql.Number == CheckViolation)
                    {
                        message = "The request breaks a data rule: " + mysql.Message;
                        return true;
                    }
                }
            }

            message = string.Empty;
            return false;
        }
    }
}
