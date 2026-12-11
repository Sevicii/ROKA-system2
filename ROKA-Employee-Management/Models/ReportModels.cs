using System.Globalization;
using ROKA_Employee_Management.Services;

namespace ROKA_Employee_Management.Models;

/// <summary>The filters of both report pages, after they were checked (ReportsService R52).</summary>
public class ReportFilter
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }              // inclusive (the last day of the range)
    public string? Department { get; set; }       // department name, null = all
    public string? Type { get; set; }             // Leave | Overtime | Undertime, null = all
    public string? Status { get; set; }           // Pending | Approved | Rejected, null = all

    public string FromText => From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string ToText => To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string RangeLabel => From.Year == To.Year
        ? $"{From.ToString("MMM d", CultureInfo.InvariantCulture)} – {To.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}"
        : $"{From.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)} – {To.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
}

/// <summary>The raw query-string values of the filters (anything can arrive here).</summary>
public class ReportFilterInput
{
    public string? From { get; set; }
    public string? To { get; set; }
    public string? Department { get; set; }
    public string? Type { get; set; }
    public string? Status { get; set; }
}

/// <summary>
/// One request in the report period, as both report pages read it. Holds no money:
/// the Manager report uses exactly this class, so a wage or allowance cannot leak there.
/// </summary>
public class ReportRequestRow
{
    public string RequestType { get; set; } = string.Empty;
    public int RequestId { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string RequesterRole { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public string? LeaveTypeName { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public long? RequestedDays { get; set; }
    public long? RequestedMinutes { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }
    public string? ReviewerName { get; set; }

    public string Key => RequestKeys.Format(RequestType, RequestId);
    public decimal Days => RequestedDays ?? 0;
    public decimal Hours => Math.Round((RequestedMinutes ?? 0) / 60m, 2);
    public string TypeLabel => RequestType == RequestTypes.Leave && !string.IsNullOrEmpty(LeaveTypeName) ? LeaveTypeName : RequestType;

    public string DurationLabel => RequestType == RequestTypes.Leave
        ? $"{RequestedDays ?? 0} day{(RequestedDays == 1 ? "" : "s")}"
        : $"{Hours.ToString("0.##", CultureInfo.InvariantCulture)} hr{(Hours == 1 ? "" : "s")}";

    public string DatesLabel => RequestType == RequestTypes.Leave
        ? (StartAt.Date == EndAt.Date
            ? StartAt.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)
            : $"{StartAt.ToString("MMM d", CultureInfo.InvariantCulture)} – {EndAt.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}")
        : $"{StartAt.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)} – {EndAt.ToString("h:mm tt", CultureInfo.InvariantCulture)}";
}

/// <summary>The Admin report also reads the leave allowance (days x wage per day at filing).</summary>
public class AdminReportRow : ReportRequestRow
{
    public decimal Allowance { get; set; }
}

/// <summary>One line of a "by department / by leave type / by month" table (Admin).</summary>
public class ReportGroup
{
    public string Label { get; set; } = string.Empty;
    public int Requests { get; set; }
    public int Pending { get; set; }
    public decimal LeaveDays { get; set; }        // Approved only
    public decimal Allowance { get; set; }        // Approved only
    public decimal OvertimeHours { get; set; }    // Approved only
    public decimal UndertimeHours { get; set; }   // Approved only

    /// <summary>0-100, the bar width relative to the biggest line of the same table.</summary>
    public int BarPercent { get; set; }
}

/// <summary>Status counts and approved totals shown in the tiles.</summary>
public class ReportTotals
{
    public int Requests { get; set; }
    public int Pending { get; set; }
    public int Approved { get; set; }
    public int Rejected { get; set; }
    public decimal LeaveDays { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal UndertimeHours { get; set; }
}

/// <summary>Everything Views/Admin/Reports.cshtml shows.</summary>
public class AdminReportViewModel
{
    public ReportFilter Filter { get; set; } = new();
    public string? FilterNotice { get; set; }      // set when a filter value was not valid and the default was used
    public List<string> Departments { get; set; } = new();
    public bool IncludesAdmins { get; set; }      // Super Admin: HR Admin and Super Admin requests are counted too

    public ReportTotals Totals { get; set; } = new();
    public decimal AllowanceTotal { get; set; }

    public List<ReportGroup> ByDepartment { get; set; } = new();
    public List<ReportGroup> ByLeaveType { get; set; } = new();
    public List<ReportGroup> ByMonth { get; set; } = new();
    public List<AdminReportRow> Rows { get; set; } = new();

    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;
}

/// <summary>One team member in the Manager report. Days and hours only, never money.</summary>
public class ManagerReportEmployee
{
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public decimal ApprovedLeaveDays { get; set; }
    public decimal PendingLeaveDays { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal UndertimeHours { get; set; }
    public int AvailableLeaveDays { get; set; }   // this year's balances, all leave types
    public int Requests { get; set; }
    public int BarPercent { get; set; }
}

/// <summary>A team member's leave balance left this year (read for the Manager report).</summary>
public class TeamBalanceRow
{
    public int EmployeeId { get; set; }
    public string EmployeeNo { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DepartmentName { get; set; } = string.Empty;
    public int AvailableDays { get; set; }
}

/// <summary>Everything Views/Manager/Reports.cshtml shows.</summary>
public class ManagerReportViewModel
{
    public ReportFilter Filter { get; set; } = new();
    public string? FilterNotice { get; set; }      // set when a filter value was not valid and the default was used
    public ReportTotals Totals { get; set; } = new();
    public List<ManagerReportEmployee> Team { get; set; } = new();
    public List<ReportRequestRow> Rows { get; set; } = new();
    public int BalanceYear { get; set; }
}

/// <summary>A CSV file to send back, or the reason it was refused.</summary>
public record ReportExport(bool Ok, int StatusCode, string Message, string FileName, byte[] Content);
