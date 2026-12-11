using System.Globalization;

namespace ROKA_Employee_Management.Models;

/// <summary>
/// Sorts audit_events.event_type ("group.what") into the tabs and the "Event Category" column of the Audit Log page.
/// The event names themselves are the constants of Data/AuditWriter.cs (AuditEvents).
/// </summary>
public static class AuditCategories
{
    public const string All = "all";
    public const string Decisions = "decisions";
    public const string Accounts = "accounts";
    public const string Coverage = "coverage";      // coverage changes AND routing
    public const string Leave = "leave";
    public const string Other = "other";            // an event name this page does not know yet (only in "All Events")

    /// <summary>The part before the dot: "decision.approved" is in the group "decision".</summary>
    public static string GroupOf(string eventType)
    {
        var dot = eventType.IndexOf('.');
        return dot < 0 ? eventType : eventType.Substring(0, dot);
    }

    /// <summary>The tab the event belongs to and the label of its category.</summary>
    public static (string Tab, string Label) For(string eventType) => GroupOf(eventType) switch
    {
        "decision" => (Decisions, "Decision"),
        "account" => (Accounts, "Account"),
        "role" => (Accounts, "Account"),
        "coverage" => (Coverage, "Coverage"),
        "routing" => (Coverage, "Routing"),
        "leave_type" => (Leave, "Leave Credits"),
        "balance" => (Leave, "Leave Credits"),
        _ => (Other, "Other")
    };

    /// <summary>The event groups of a tab, or null for "all" (and for anything that is not a tab).</summary>
    public static string[]? GroupsForTab(string? tab) => tab switch
    {
        Decisions => new[] { "decision" },
        Accounts => new[] { "account", "role" },
        Coverage => new[] { "coverage", "routing" },
        Leave => new[] { "leave_type", "balance" },
        _ => null
    };

    public static bool IsTab(string? tab) => GroupsForTab(tab) != null;
}

/// <summary>One audit_events row as it is read from the database (with the actor's name and role).</summary>
public class AuditEventRow
{
    public long EventId { get; set; }
    public DateTime OccurredAt { get; set; }
    public int? ActorId { get; set; }
    public string? ActorName { get; set; }
    public string? ActorRole { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? Reason { get; set; }
}

/// <summary>The four numbers behind the stat cards (this calendar month) and the size of the whole log.</summary>
public class AuditStats
{
    public long LoggedThisMonth { get; set; }
    public long DecisionsThisMonth { get; set; }
    public long AccountEditsThisMonth { get; set; }
    public long CoverageThisMonth { get; set; }
    public long TotalEvents { get; set; }
}

/// <summary>One changed field in the View popup.</summary>
public record AuditChange(string Field, string Before, string After);

/// <summary>One row of the table, with everything the View popup shows.</summary>
public class AuditLogRow
{
    public long EventId { get; set; }

    /// <summary>"Dec 09, 2026 - 14:22"</summary>
    public string When { get; set; } = string.Empty;

    /// <summary>"2026-12-09 14:22:07" (for sorting and the popup)</summary>
    public string WhenIso { get; set; } = string.Empty;

    /// <summary>"HR Admin (Me)", "Sarah Jenkins (Manager)" or "System Router".</summary>
    public string Actor { get; set; } = string.Empty;

    public string TabKey { get; set; } = AuditCategories.Other;
    public string CategoryLabel { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;

    /// <summary>"Approved #OT-007 (Mark Dela Cruz · Overtime 2.5 hrs)"</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>"#OT-007 (Overtime request)", "Johnn Smith (EMP-0012)", "Engineering" ...</summary>
    public string Target { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;
    public List<AuditChange> Changes { get; set; } = new();

    /// <summary>The changes as JSON for the View popup (data-changes).</summary>
    public string ChangesJson { get; set; } = "[]";

    /// <summary>Lower-cased text the search box looks in.</summary>
    public string SearchText { get; set; } = string.Empty;
}

/// <summary>Everything Views/Admin/AuditLog.cshtml shows.</summary>
public class AuditLogViewModel
{
    // ---------------- Stat cards (this month) ----------------

    public long LoggedThisMonth { get; set; }
    public long DecisionsThisMonth { get; set; }
    public long AccountEditsThisMonth { get; set; }
    public long CoverageThisMonth { get; set; }

    /// <summary>"December 2026" (tooltip of the cards).</summary>
    public string MonthLabel { get; set; } = string.Empty;

    /// <summary>"1,420 Entries" / "1 Entry"</summary>
    public string LoggedLabel => Count(LoggedThisMonth, "Entry", "Entries");

    /// <summary>"312 Decisions" / "1 Decision"</summary>
    public string DecisionsLabel => Count(DecisionsThisMonth, "Decision", "Decisions");

    /// <summary>"48 Changes" / "1 Change"</summary>
    public string AccountEditsLabel => Count(AccountEditsThisMonth, "Change", "Changes");

    /// <summary>"19 Updates" / "1 Update"</summary>
    public string CoverageLabel => Count(CoverageThisMonth, "Update", "Updates");

    private static string Count(long n, string one, string many) =>
        n.ToString("N0", CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    // ---------------- Table ----------------

    /// <summary>All entries ever written (the table shows the newest ones).</summary>
    public long TotalEvents { get; set; }

    /// <summary>Newest first.</summary>
    public List<AuditLogRow> Rows { get; set; } = new();

    /// <summary>True when the log is longer than what the table shows (Export CSV still has everything).</summary>
    public bool IsCapped => TotalEvents > Rows.Count;

    // ---------------- Notification bell ----------------

    public int PendingAdminReview { get; set; }
    public bool HasNotifications => PendingAdminReview > 0;
}

/// <summary>The answer of the CSV export: the file, or why there is none.</summary>
public record AuditExport(bool Ok, int StatusCode, string Message, string FileName, byte[] Content);
