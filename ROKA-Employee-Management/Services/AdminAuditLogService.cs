using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ROKA_Employee_Management.Data;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// The rules for the Admin "Audit Log" page. Same idea as the other Admin services: the database checks
    /// nothing, controllers call these methods, and these methods call the repositories after the rules pass.
    ///
    /// R40 Admin only      Only an Admin whose employee record AND login are Active can read or export the log
    ///                     (the same check as R14). The page itself needs the Admin role as well.
    /// R41 Append only     This service only reads. Nothing in the application edits or deletes an audit entry;
    ///                     entries are appended by Data/AuditWriter.cs inside the transaction of the change itself.
    /// R42 No credentials  The log never holds a password, a hash or a token (AuditWriter lists the columns it
    ///                     copies). As a second safety net, any value whose name looks like a credential is removed
    ///                     before it is shown or exported, even if a future event ever stored one.
    /// R43 Wording         Category, actor, target and summary are worked out from the event name and the stored
    ///                     before / after values. An entry without an actor is the system (the router).
    ///                     The wage and department of the time stay as they were written: names are never looked
    ///                     up again for the snapshot values, so history keeps showing what was true then.
    /// R44 Export          The CSV has the entries of the selected tab (and search), newest first, at most
    ///                     MaxExportRows. Every cell that could be read as a spreadsheet formula (= + - @) is
    ///                     defused, and the file is UTF-8 with a byte-order mark so Excel reads it correctly.
    ///
    /// Which actions write entries is listed in Data/AuditWriter.cs (AuditEvents).
    /// </summary>
    public class AdminAuditLogService
    {
        /// <summary>How many of the newest entries the page lists. Export CSV is not limited by this.</summary>
        public const int PageRows = 500;

        public const int MaxExportRows = 50000;

        private static readonly Regex CredentialKey = new("password|passwd|hash|secret|token|credential", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Fields stored as 1 / 0 that read better as Yes / No.</summary>
        private static readonly HashSet<string> YesNoKeys = new() { "isPaid", "allowAdjustments", "isActive", "reviewAvailable" };

        private static readonly Dictionary<string, string> FieldLabels = new()
        {
            ["assignedReviewerId"] = "Assigned reviewer",
            ["fallbackManager"] = "Fallback manager",
            ["accessRole"] = "Access role",
            ["employmentStatus"] = "Employment status",
            ["accountStatus"] = "Account status",
            ["employeeNo"] = "Employee no.",
            ["jobTitle"] = "Job title",
            ["wagePerDay"] = "Wage per day",
            ["employmentType"] = "Employment type",
            ["hireDate"] = "Hire date",
            ["isPaid"] = "Paid leave",
            ["entitlementDays"] = "Default entitlement (days)",
            ["maxCarryoverDays"] = "Max carry-over (days)",
            ["allowAdjustments"] = "Allow adjustments",
            ["isActive"] = "Active",
            ["entitlement"] = "Entitlement (days)",
            ["carryover"] = "Carryover (days)",
            ["adjustment"] = "Adjustment (days)",
            ["balancesCreated"] = "Balances created",
            ["reviewAvailable"] = "Available for review"
        };

        /// <summary>
        /// For these events only the listed fields are shown as "changes"; the other stored values
        /// (who the request belongs to, its type ...) are context for the summary, not changes.
        /// Every event not listed here shows all its fields.
        /// </summary>
        private static readonly Dictionary<string, string[]> ChangeFields = new()
        {
            [AuditEvents.DecisionApproved] = new[] { "status" },
            [AuditEvents.DecisionRejected] = new[] { "status" },
            [AuditEvents.RoutingAssigned] = new[] { "assignedReviewerId" },
            [AuditEvents.RoutingClaimed] = new[] { "assignedReviewerId" },
            [AuditEvents.RoutingReassigned] = new[] { "assignedReviewerId" },
            [AuditEvents.CoverageFallbackChanged] = new[] { "fallbackManager" },
            [AuditEvents.BalanceUpdated] = new[] { "entitlement", "carryover", "adjustment" },
            [AuditEvents.ManagerAway] = new[] { "reviewAvailable" },
            [AuditEvents.ManagerAvailable] = new[] { "reviewAvailable" },
            // A password event only stores the person's name (for the summary); there is no field change to show.
            [AuditEvents.AccountPasswordReset] = Array.Empty<string>(),
            [AuditEvents.AccountPasswordChanged] = Array.Empty<string>()
        };

        private readonly AuditLogRepository _audit;
        private readonly RequestRepository _requests;
        private readonly AdminRepository _admin;

        public AdminAuditLogService(AuditLogRepository audit, RequestRepository requests, AdminRepository admin)
        {
            _audit = audit;
            _requests = requests;
            _admin = admin;
        }

        private record Lookups(Dictionary<int, string> Employees, Dictionary<int, string> Departments);

        // =====================================================================
        // Page data (read only)
        // =====================================================================

        public async Task<AuditLogViewModel> BuildPageAsync(int adminId)
        {
            var stats = await _audit.GetStatsAsync();
            var events = await _audit.GetLatestAsync(PageRows);
            var lookups = new Lookups(await _audit.GetEmployeeNamesAsync(), await _audit.GetDepartmentNamesAsync());
            var queue = await _admin.GetStatsAsync(adminId);                                // only for the notification bell

            return new AuditLogViewModel
            {
                LoggedThisMonth = stats.LoggedThisMonth,
                DecisionsThisMonth = stats.DecisionsThisMonth,
                AccountEditsThisMonth = stats.AccountEditsThisMonth,
                CoverageThisMonth = stats.CoverageThisMonth,
                MonthLabel = DateTime.Now.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                TotalEvents = stats.TotalEvents,
                Rows = events.Select(e => ToRow(e, adminId, lookups)).ToList(),
                PendingAdminReview = (int)queue.PendingAdminReview
            };
        }

        // =====================================================================
        // Export CSV
        // =====================================================================

        /// <summary>tab is one of the page's tabs ("decisions", "accounts", "coverage", "leave"); anything else means every entry.</summary>
        public async Task<AuditExport> ExportAsync(int adminId, string? tab, string? search)
        {
            var admin = await _requests.GetRequesterAsync(adminId);                  // R40
            if (admin == null || !Roles.IsAdmin(admin.AccessRole))
                return Refused(403, "Only an HR Admin or Super Admin can do this.");
            if (admin.EmploymentStatus != "Active" || admin.AccountStatus != "Active")
                return Refused(403, "Your account is inactive.");

            tab = (tab ?? string.Empty).Trim().ToLowerInvariant();
            var tabKey = AuditCategories.IsTab(tab) ? tab : AuditCategories.All;

            var events = await _audit.GetForExportAsync(AuditCategories.GroupsForTab(tabKey), MaxExportRows);
            var lookups = new Lookups(await _audit.GetEmployeeNamesAsync(), await _audit.GetDepartmentNamesAsync());
            var rows = events.Select(e => ToRow(e, adminId, lookups));

            var term = (search ?? string.Empty).Trim().ToLowerInvariant();
            if (term.Length > 0)
                rows = rows.Where(r => r.SearchText.Contains(term));

            var fileName = $"roka-audit-log-{tabKey}-{DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.csv";
            return new AuditExport(true, 200, "OK", fileName, BuildCsv(rows));
        }

        private static AuditExport Refused(int status, string message) =>
            new(false, status, message, string.Empty, Array.Empty<byte>());

        /// <summary>R44.</summary>
        private static byte[] BuildCsv(IEnumerable<AuditLogRow> rows) =>
            CsvWriter.Build(
                new[] { "Timestamp", "Actor", "Category", "Event", "Target", "Summary", "Reason", "Changes" },
                rows.Select(r => new[]
                {
                    r.WhenIso, r.Actor, r.CategoryLabel, r.EventType, r.Target, r.Summary, r.Reason,
                    string.Join("; ", r.Changes.Select(c => $"{c.Field}: {c.Before} -> {c.After}"))
                }));

        // =====================================================================
        // Wording (R43)
        // =====================================================================

        private static AuditLogRow ToRow(AuditEventRow e, int viewerId, Lookups lookups)
        {
            var (tab, category) = AuditCategories.For(e.EventType);
            var oldValues = Parse(e.OldValues);                                       // R42
            var newValues = Parse(e.NewValues);
            var changes = ChangesOf(e, oldValues, newValues, lookups);
            var summary = Summarize(e, oldValues, newValues, changes, lookups);
            var target = TargetOf(e, oldValues, newValues, lookups);
            var actor = ActorOf(e, viewerId);
            var when = e.OccurredAt.ToString("MMM dd, yyyy - HH:mm", CultureInfo.InvariantCulture);
            var reason = (e.Reason ?? string.Empty).Trim();

            var search = string.Join(" ", new[]
            {
                "#" + e.EventId.ToString(CultureInfo.InvariantCulture), when, actor, category, e.EventType, summary, target, reason,
                string.Join(" ", changes.Select(c => $"{c.Field} {c.Before} {c.After}"))
            }).ToLowerInvariant();

            return new AuditLogRow
            {
                EventId = e.EventId,
                When = when,
                WhenIso = e.OccurredAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Actor = actor,
                TabKey = tab,
                CategoryLabel = category,
                EventType = e.EventType,
                Summary = summary,
                Target = target,
                Reason = reason,
                Changes = changes,
                ChangesJson = JsonSerializer.Serialize(changes.Select(c => new { field = c.Field, before = c.Before, after = c.After })),
                SearchText = search
            };
        }

        /// <summary>R42: the stored JSON as simple text values; credential-like names are dropped here.</summary>
        private static Dictionary<string, string?> Parse(string? json)
        {
            var result = new Dictionary<string, string?>();
            if (string.IsNullOrWhiteSpace(json)) return result;

            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;

                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (CredentialKey.IsMatch(property.Name)) continue;

                    string? text = property.Value.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => property.Value.GetString(),
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        _ => property.Value.GetRawText()
                    };
                    result[property.Name] = text;
                }
            }
            catch (JsonException)
            {
                // An entry whose values are not valid JSON is still listed, just without details.
            }

            return result;
        }

        private static string Val(Dictionary<string, string?> values, string key) =>
            values.TryGetValue(key, out var v) && v != null ? v : string.Empty;

        /// <summary>The value of a field from the "after" snapshot, or from the "before" one when the after has none.</summary>
        private static string Either(Dictionary<string, string?> after, Dictionary<string, string?> before, string key)
        {
            var v = Val(after, key);
            return v.Length > 0 ? v : Val(before, key);
        }

        private static string RoleLabel(string? role) => role switch
        {
            "Admin" => "HR Admin",
            "Super Admin" => "Super Admin",
            "Manager" => "Manager",
            "Employee" => "Employee",
            _ => string.IsNullOrWhiteSpace(role) ? "Unknown" : role
        };

        private static string? RequestTypeOf(string entityType) => entityType switch
        {
            "leave_request" => RequestTypes.Leave,
            "overtime_request" => RequestTypes.Overtime,
            "undertime_request" => RequestTypes.Undertime,
            _ => null
        };

        /// <summary>"#OT-007" for a request entry, otherwise the stored id.</summary>
        private static string KeyOf(AuditEventRow e)
        {
            var requestType = RequestTypeOf(e.EntityType);
            return requestType != null && int.TryParse(e.EntityId, out var id)
                ? RequestKeys.Format(requestType, id)
                : e.EntityId;
        }

        private static string ActorOf(AuditEventRow e, int viewerId)
        {
            if (e.ActorId == null)
                return AuditCategories.GroupOf(e.EventType) == "routing" ? "System Router" : "System";

            var role = RoleLabel(e.ActorRole);
            if (e.ActorId == viewerId) return $"{role} (Me)";

            var name = string.IsNullOrWhiteSpace(e.ActorName) ? "Unknown" : e.ActorName;
            return $"{name} ({role})";
        }

        private static string ReviewerName(string? id, Lookups lookups)
        {
            if (string.IsNullOrEmpty(id)) return "Admin Queue";
            return int.TryParse(id, out var number) && lookups.Employees.TryGetValue(number, out var name) ? name : "#" + id;
        }

        private static string TargetOf(AuditEventRow e, Dictionary<string, string?> oldValues, Dictionary<string, string?> newValues, Lookups lookups)
        {
            var requestType = RequestTypeOf(e.EntityType);
            if (requestType != null)
                return $"{KeyOf(e)} ({requestType} request)";

            switch (e.EntityType)
            {
                case "employee":
                    var name = Either(newValues, oldValues, "name");
                    var number = Either(newValues, oldValues, "employeeNo");
                    if (name.Length == 0) return "Employee #" + e.EntityId;
                    return number.Length > 0 ? $"{name} ({number})" : name;

                case "department":
                    return int.TryParse(e.EntityId, out var departmentId) && lookups.Departments.TryGetValue(departmentId, out var department)
                        ? department
                        : "Department #" + e.EntityId;

                case "leave_type":
                    var leaveType = Either(newValues, oldValues, "name");
                    return leaveType.Length > 0 ? leaveType : "Leave type #" + e.EntityId;

                case "leave_balance":
                    var holder = Either(newValues, oldValues, "employee");
                    var holderNo = Either(newValues, oldValues, "employeeNo");
                    if (holder.Length == 0) return "Leave balance " + e.EntityId;
                    return holderNo.Length > 0 ? $"{holder} ({holderNo})" : holder;

                case "leave_balance_year":
                    return "Leave balances " + e.EntityId;

                default:
                    return $"{e.EntityType} #{e.EntityId}";
            }
        }

        /// <summary>The fields that changed (or, for a new record, all of its fields), in readable form.</summary>
        private static List<AuditChange> ChangesOf(AuditEventRow e, Dictionary<string, string?> oldValues,
                                                   Dictionary<string, string?> newValues, Lookups lookups)
        {
            ChangeFields.TryGetValue(e.EventType, out var only);

            var keys = new List<string>(newValues.Keys);
            foreach (var key in oldValues.Keys)
                if (!keys.Contains(key)) keys.Add(key);

            var changes = new List<AuditChange>();
            foreach (var key in keys)
            {
                if (only != null && !only.Contains(key)) continue;

                oldValues.TryGetValue(key, out var before);
                newValues.TryGetValue(key, out var after);

                // With a "before" snapshot, unchanged fields are not changes.
                if (oldValues.Count > 0 && before == after) continue;

                // "None → None" or "Admin queue → Admin queue" says nothing, so it is not shown.
                var shownBefore = Show(key, before, lookups);
                var shownAfter = Show(key, after, lookups);
                if (shownBefore == shownAfter) continue;

                changes.Add(new AuditChange(Label(key), shownBefore, shownAfter));
            }

            return changes;
        }

        private static string Label(string key)
        {
            if (FieldLabels.TryGetValue(key, out var label)) return label;

            var spaced = Regex.Replace(key, "(?<=[a-z0-9])(?=[A-Z])", " ").ToLowerInvariant();
            return spaced.Length == 0 ? key : char.ToUpperInvariant(spaced[0]) + spaced.Substring(1);
        }

        private static string Show(string key, string? value, Lookups lookups)
        {
            if (key == "assignedReviewerId")
                return string.IsNullOrEmpty(value) ? "Admin queue (unassigned)" : ReviewerName(value, lookups);

            if (key == "fallbackManager" && string.IsNullOrEmpty(value)) return "None";

            if (YesNoKeys.Contains(key))
                return value switch { "1" or "true" => "Yes", "0" or "false" => "No", _ => "—" };

            if (string.IsNullOrEmpty(value)) return "—";

            return key == "accessRole" ? RoleLabel(value) : value;
        }

        /// <summary>"2 days" or "2.5 hrs" from the values stored with a decision.</summary>
        private static string Duration(Dictionary<string, string?> values)
        {
            var c = CultureInfo.InvariantCulture;

            if (decimal.TryParse(Val(values, "days"), NumberStyles.Number, c, out var days))
                return days == 1 ? "1 day" : $"{days.ToString("0.##", c)} days";

            if (decimal.TryParse(Val(values, "minutes"), NumberStyles.Number, c, out var minutes))
            {
                var hours = minutes / 60m;
                return hours == 1 ? "1 hr" : $"{hours.ToString("0.##", c)} hrs";
            }

            return string.Empty;
        }

        private static string Summarize(AuditEventRow e, Dictionary<string, string?> oldValues, Dictionary<string, string?> newValues,
                                        List<AuditChange> changes, Lookups lookups)
        {
            var key = KeyOf(e);
            var name = Either(newValues, oldValues, "name");
            var requester = Val(newValues, "requester");

            switch (e.EventType)
            {
                case AuditEvents.DecisionApproved:
                case AuditEvents.DecisionRejected:
                    {
                        var verb = e.EventType == AuditEvents.DecisionApproved ? "Approved" : "Rejected";
                        var type = Val(newValues, "requestType");
                        var what = type == RequestTypes.Leave && Val(newValues, "leaveType").Length > 0 ? Val(newValues, "leaveType") : type;
                        var details = string.Join(" · ", new[] { requester, $"{what} {Duration(newValues)}".Trim() }.Where(x => x.Length > 0));
                        return details.Length > 0 ? $"{verb} {key} ({details})" : $"{verb} {key}";
                    }

                case AuditEvents.RoutingAssigned:
                    {
                        var who = string.Join(", ", new[] { requester, Val(newValues, "department") }.Where(x => x.Length > 0));
                        var to = ReviewerName(Val(newValues, "assignedReviewerId"), lookups);
                        return who.Length > 0 ? $"Routed {key} ({who}) to {to}" : $"Routed {key} to {to}";
                    }

                case AuditEvents.RoutingClaimed:
                    {
                        var details = string.Join(" · ", new[] { requester, Val(newValues, "requestType") }.Where(x => x.Length > 0));
                        return details.Length > 0 ? $"Claimed {key} ({details}) for review" : $"Claimed {key} for review";
                    }

                case AuditEvents.RoutingReassigned:
                    return $"Re-routed {key} from {ReviewerName(Val(oldValues, "assignedReviewerId"), lookups)} to {ReviewerName(Val(newValues, "assignedReviewerId"), lookups)}";

                case AuditEvents.CoverageFallbackChanged:
                    {
                        var department = int.TryParse(e.EntityId, out var departmentId) && lookups.Departments.TryGetValue(departmentId, out var d)
                            ? d
                            : "department #" + e.EntityId;
                        var oldManager = Val(oldValues, "fallbackManager");
                        var newManager = Val(newValues, "fallbackManager");

                        if (newManager.Length == 0) return $"Removed {oldManager} as fallback for {department}";
                        if (oldManager.Length == 0) return $"Assigned {newManager} as fallback for {department}";
                        return $"Changed fallback for {department} from {oldManager} to {newManager}";
                    }

                case AuditEvents.AccountCreated:
                    return $"Created {RoleLabel(Val(newValues, "accessRole"))} account for {name}";

                case AuditEvents.AccountUpdated:
                    return $"Updated profile of {name}{ChangedFields(changes)}";

                case AuditEvents.RoleChanged:
                    return $"Changed role of {name} from {RoleLabel(Val(oldValues, "accessRole"))} to {RoleLabel(Val(newValues, "accessRole"))}";

                case AuditEvents.AccountActivated:
                    return $"Activated account of {name}";

                case AuditEvents.AccountDeactivated:
                    return $"Deactivated account of {name}";

                case AuditEvents.AccountPasswordReset:
                    return $"Reset password of {name}";

                case AuditEvents.AccountPasswordChanged:
                    return $"{name} changed their own password";

                case AuditEvents.LeaveTypeCreated:
                    return $"Created leave type {name} ({Val(newValues, "entitlementDays")} days by default)";

                case AuditEvents.LeaveTypeUpdated:
                    return $"Updated leave type {name}{ChangedFields(changes)}";

                case AuditEvents.LeaveTypeActivated:
                    return $"Activated leave type {name}";

                case AuditEvents.BalanceUpdated:
                    return $"Updated {Either(newValues, oldValues, "leaveType")} balance {Either(newValues, oldValues, "year")} of {Either(newValues, oldValues, "employee")}{ChangedFields(changes)}";

                case AuditEvents.BalancesCreated:
                    return $"Created {Val(newValues, "balancesCreated")} missing leave balances for {Val(newValues, "year")}";

                case AuditEvents.LeaveTypeDeactivated:
                    return $"Deactivated leave type {name}";

                case AuditEvents.DepartmentCreated:
                    return $"Created department {name}";

                case AuditEvents.DepartmentUpdated:
                    return $"Updated department {name}{ChangedFields(changes)}";

                case AuditEvents.DepartmentActivated:
                    return $"Reactivated department {name}";

                case AuditEvents.DepartmentDeactivated:
                    return $"Deactivated department {name}";

                case AuditEvents.ManagerAway:
                    return $"Marked {name} as away (not reviewing)";

                case AuditEvents.ManagerAvailable:
                    return $"Marked {name} as available for review";

                default:
                    return $"{e.EventType} on {e.EntityType} #{e.EntityId}";
            }
        }

        /// <summary>" (department, wage per day)": the names of the changed fields, at most four.</summary>
        private static string ChangedFields(List<AuditChange> changes)
        {
            if (changes.Count == 0) return string.Empty;

            var names = changes.Select(c => c.Field.ToLowerInvariant()).ToList();
            var shown = string.Join(", ", names.Take(4));
            return names.Count > 4 ? $" ({shown} and {names.Count - 4} more)" : $" ({shown})";
        }
    }
}
