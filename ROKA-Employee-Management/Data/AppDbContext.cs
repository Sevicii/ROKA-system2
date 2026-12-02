using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ROKA_Employee_Management.Models;
using ROKA_Employee_Management.Models.Entities;

namespace ROKA_Employee_Management.Data
{
    /// <summary>
    /// Maps the MySQL schema in Database/roka_schema_mysql.sql.
    /// That script owns the schema (tables, CHECK constraints, triggers,
    /// procedures and views). Create the database from it; do not use EF Core
    /// migrations, because they cannot create the triggers the workflow relies on.
    /// </summary>
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Department> Departments => Set<Department>();
        public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
        public DbSet<Employee> Employees => Set<Employee>();
        public DbSet<EmployeeLeaveBalance> EmployeeLeaveBalances => Set<EmployeeLeaveBalance>();
        public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
        public DbSet<OvertimeRequest> OvertimeRequests => Set<OvertimeRequest>();
        public DbSet<UndertimeRequest> UndertimeRequests => Set<UndertimeRequest>();
        public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
        public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

        public DbSet<EmployeeLeaveBalanceView> EmployeeLeaveBalanceViews => Set<EmployeeLeaveBalanceView>();
        public DbSet<RequestOverview> RequestOverviews => Set<RequestOverview>();

        // 'Super Admin' contains a space, so roles need an explicit converter.
        private static readonly ValueConverter<AccessRole, string> AccessRoleConverter = new(
            role => role == AccessRole.SuperAdmin ? "Super Admin" : role.ToString(),
            value => value == "Super Admin" ? AccessRole.SuperAdmin : Enum.Parse<AccessRole>(value));

        // MySql.EntityFrameworkCore writes DateOnly but cannot read it back from a DATE
        // column, so DateOnly values travel as DateTime.
        private sealed class DateOnlyConverter : ValueConverter<DateOnly, DateTime>
        {
            public DateOnlyConverter() : base(
                d => d.ToDateTime(TimeOnly.MinValue),
                dt => DateOnly.FromDateTime(dt))
            {
            }
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.Properties<DateOnly>().HaveConversion<DateOnlyConverter>().HaveColumnType("date");
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Department>(e =>
            {
                e.ToTable("departments");
                e.HasKey(x => x.DepartmentId);
                e.Property(x => x.DepartmentId).HasColumnName("department_id");
                e.Property(x => x.DepartmentName).HasColumnName("department_name").HasMaxLength(100).IsRequired();
                e.HasIndex(x => x.DepartmentName).IsUnique();
                e.Property(x => x.Description).HasColumnName("description").HasMaxLength(255);
                e.Property(x => x.IsActive).HasColumnName("is_active");
                e.Property(x => x.FallbackManagerId).HasColumnName("fallback_manager_id");
                e.HasOne(x => x.FallbackManager).WithMany()
                    .HasForeignKey(x => x.FallbackManagerId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<LeaveType>(e =>
            {
                e.ToTable("leave_types");
                e.HasKey(x => x.LeaveTypeId);
                e.Property(x => x.LeaveTypeId).HasColumnName("leave_type_id");
                e.Property(x => x.LeaveTypeName).HasColumnName("leave_type_name").HasMaxLength(50).IsRequired();
                e.HasIndex(x => x.LeaveTypeName).IsUnique();
                e.Property(x => x.Description).HasColumnName("description").HasMaxLength(255);
                e.Property(x => x.IsPaid).HasColumnName("is_paid");
                e.Property(x => x.DefaultEntitlementDays).HasColumnName("default_entitlement_days");
                e.Property(x => x.IsActive).HasColumnName("is_active");
            });

            modelBuilder.Entity<Employee>(e =>
            {
                e.ToTable("employees");
                e.HasKey(x => x.EmployeeId);
                e.Property(x => x.EmployeeId).HasColumnName("employee_id");
                e.Property(x => x.EmployeeNo).HasColumnName("employee_no").HasMaxLength(30).IsRequired();
                e.HasIndex(x => x.EmployeeNo).IsUnique();
                e.Property(x => x.DepartmentId).HasColumnName("department_id");
                e.Property(x => x.ManagerId).HasColumnName("manager_id");
                e.Property(x => x.FirstName).HasColumnName("first_name").HasMaxLength(100).IsRequired();
                e.Property(x => x.LastName).HasColumnName("last_name").HasMaxLength(100).IsRequired();
                e.Property(x => x.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
                e.HasIndex(x => x.Email).IsUnique();
                e.Property(x => x.JobTitle).HasColumnName("job_title").HasMaxLength(100).IsRequired();
                e.Property(x => x.WagePerDay).HasColumnName("wage_per_day").HasPrecision(12, 2);
                e.Property(x => x.EmploymentType).HasColumnName("employment_type").HasMaxLength(30).IsRequired();
                e.Property(x => x.HireDate).HasColumnName("hire_date");
                e.Property(x => x.EmploymentStatus).HasColumnName("employment_status")
                    .HasConversion<string>().HasMaxLength(10);
                e.Property(x => x.AccessRole).HasColumnName("access_role")
                    .HasConversion(AccessRoleConverter).HasMaxLength(20);
                e.Property(x => x.ReviewAvailable).HasColumnName("review_available");
                e.Ignore(x => x.FullName);

                e.HasOne(x => x.Department).WithMany(d => d.Employees)
                    .HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Manager).WithMany(m => m.DirectReports)
                    .HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<EmployeeLeaveBalance>(e =>
            {
                e.ToTable("employee_leave_balances");
                e.HasKey(x => new { x.EmployeeId, x.LeaveTypeId, x.BalanceYear });
                e.Property(x => x.EmployeeId).HasColumnName("employee_id");
                e.Property(x => x.LeaveTypeId).HasColumnName("leave_type_id");
                e.Property(x => x.BalanceYear).HasColumnName("balance_year");
                e.Property(x => x.EntitlementDays).HasColumnName("entitlement_days");
                e.Property(x => x.CarryoverDays).HasColumnName("carryover_days");
                e.Property(x => x.AdjustmentDays).HasColumnName("adjustment_days");
                DatabaseOwned(e.Property(x => x.ApprovedDays).HasColumnName("approved_days")
                    .ValueGeneratedOnAddOrUpdate());
                e.Ignore(x => x.TotalCreditDays);
                e.Ignore(x => x.RemainingDays);

                e.HasOne(x => x.Employee).WithMany()
                    .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.LeaveType).WithMany()
                    .HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<LeaveRequest>(e =>
            {
                e.ToTable("leave_requests");
                e.HasKey(x => x.LeaveRequestId);
                e.Property(x => x.LeaveRequestId).HasColumnName("leave_request_id");
                e.Property(x => x.EmployeeId).HasColumnName("employee_id");
                e.Property(x => x.LeaveTypeId).HasColumnName("leave_type_id");
                e.Property(x => x.BalanceYear).HasColumnName("balance_year");
                e.Property(x => x.StartDate).HasColumnName("start_date");
                e.Property(x => x.EndDate).HasColumnName("end_date");
                e.Property(x => x.RequestedDays).HasColumnName("requested_days")
                    .HasComputedColumnSql("DATEDIFF(end_date, start_date) + 1", stored: false);
                DatabaseOwned(e.Property(x => x.WagePerDayApplied).HasColumnName("wage_per_day_applied")
                    .HasPrecision(12, 2).ValueGeneratedOnAdd());
                e.Property(x => x.LeaveAllowance).HasColumnName("leave_allowance").HasPrecision(18, 2)
                    .HasComputedColumnSql("requested_days * wage_per_day_applied", stored: false);
                e.Property(x => x.Reason).HasColumnName("reason").IsRequired();
                e.Property(x => x.ContinuesLeaveRequestId).HasColumnName("continues_leave_request_id");
                e.HasIndex(x => x.ContinuesLeaveRequestId).IsUnique();
                MapReviewColumns(e);

                e.HasOne(x => x.Employee).WithMany()
                    .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.LeaveType).WithMany()
                    .HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Balance).WithMany()
                    .HasForeignKey(x => new { x.EmployeeId, x.LeaveTypeId, x.BalanceYear })
                    .OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.AssignedReviewer).WithMany()
                    .HasForeignKey(x => x.AssignedReviewerId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Reviewer).WithMany()
                    .HasForeignKey(x => x.ReviewedBy).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.ContinuesLeaveRequest).WithOne()
                    .HasForeignKey<LeaveRequest>(x => x.ContinuesLeaveRequestId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<OvertimeRequest>(e =>
            {
                e.ToTable("overtime_requests");
                e.HasKey(x => x.OvertimeRequestId);
                e.Property(x => x.OvertimeRequestId).HasColumnName("overtime_request_id");
                MapTimeRangeRequest(e);
            });

            modelBuilder.Entity<UndertimeRequest>(e =>
            {
                e.ToTable("undertime_requests");
                e.HasKey(x => x.UndertimeRequestId);
                e.Property(x => x.UndertimeRequestId).HasColumnName("undertime_request_id");
                MapTimeRangeRequest(e);
            });

            modelBuilder.Entity<UserAccount>(e =>
            {
                e.ToTable("user_accounts");
                e.HasKey(x => x.UserAccountId);
                e.Property(x => x.UserAccountId).HasColumnName("user_account_id");
                e.Property(x => x.EmployeeId).HasColumnName("employee_id");
                e.Property(x => x.LoginEmail).HasColumnName("login_email").HasMaxLength(254).IsRequired();
                e.HasIndex(x => x.LoginEmail).IsUnique();
                e.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(512).IsRequired();
                e.Property(x => x.AccountStatus).HasColumnName("account_status")
                    .HasConversion<string>().HasMaxLength(10);
                e.Property(x => x.CreatedByEmployeeId).HasColumnName("created_by_employee_id");
                e.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasOne(x => x.Employee).WithOne(emp => emp.UserAccount)
                    .HasForeignKey<UserAccount>(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.CreatedBy).WithMany()
                    .HasForeignKey(x => x.CreatedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<AuditEvent>(e =>
            {
                e.ToTable("audit_events");
                e.HasKey(x => x.AuditEventId);
                e.Property(x => x.AuditEventId).HasColumnName("audit_event_id");
                e.Property(x => x.ActorEmployeeId).HasColumnName("actor_employee_id");
                e.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(60).IsRequired();
                e.Property(x => x.EntityType).HasColumnName("entity_type").HasMaxLength(50).IsRequired();
                e.Property(x => x.EntityId).HasColumnName("entity_id").HasMaxLength(100).IsRequired();
                e.Property(x => x.OccurredAt).HasColumnName("occurred_at").HasDefaultValueSql("CURRENT_TIMESTAMP(6)");
                e.Property(x => x.OldValues).HasColumnName("old_values").HasColumnType("json");
                e.Property(x => x.NewValues).HasColumnName("new_values").HasColumnType("json");
                e.Property(x => x.Reason).HasColumnName("reason");

                e.HasOne(x => x.Actor).WithMany()
                    .HasForeignKey(x => x.ActorEmployeeId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<EmployeeLeaveBalanceView>(e =>
            {
                e.ToView("v_employee_leave_balances");
                e.HasNoKey();
                e.Property(x => x.EmployeeId).HasColumnName("employee_id");
                e.Property(x => x.LeaveTypeId).HasColumnName("leave_type_id");
                e.Property(x => x.LeaveTypeName).HasColumnName("leave_type_name");
                e.Property(x => x.BalanceYear).HasColumnName("balance_year");
                e.Property(x => x.EntitlementDays).HasColumnName("entitlement_days");
                e.Property(x => x.CarryoverDays).HasColumnName("carryover_days");
                e.Property(x => x.AdjustmentDays).HasColumnName("adjustment_days");
                e.Property(x => x.TotalCreditDays).HasColumnName("total_credit_days");
                e.Property(x => x.ApprovedDays).HasColumnName("approved_days");
                e.Property(x => x.PendingDays).HasColumnName("pending_days");
                e.Property(x => x.RemainingDays).HasColumnName("remaining_days");
                e.Property(x => x.ApprovedDaysCheck).HasColumnName("approved_days_check");
            });

            modelBuilder.Entity<RequestOverview>(e =>
            {
                e.ToView("v_request_overview");
                e.HasNoKey();
                e.Property(x => x.RequestType).HasColumnName("request_type");
                e.Property(x => x.RequestId).HasColumnName("request_id");
                e.Property(x => x.RequesterId).HasColumnName("requester_id");
                e.Property(x => x.RequesterName).HasColumnName("requester_name");
                e.Property(x => x.RequesterRole).HasColumnName("requester_role").HasConversion(AccessRoleConverter);
                e.Property(x => x.RequesterDepartmentId).HasColumnName("requester_department_id");
                e.Property(x => x.RequesterManagerId).HasColumnName("requester_manager_id");
                e.Property(x => x.LeaveTypeName).HasColumnName("leave_type_name");
                e.Property(x => x.StartAt).HasColumnName("start_at");
                e.Property(x => x.EndAt).HasColumnName("end_at");
                e.Property(x => x.RequestedDays).HasColumnName("requested_days");
                e.Property(x => x.RequestedMinutes).HasColumnName("requested_minutes");
                e.Property(x => x.Reason).HasColumnName("reason");
                e.Property(x => x.Status).HasColumnName("status").HasConversion<string>();
                e.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
                e.Property(x => x.AssignedReviewerId).HasColumnName("assigned_reviewer_id");
                e.Property(x => x.ReviewedBy).HasColumnName("reviewed_by");
                e.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
                e.Property(x => x.ReviewRemarks).HasColumnName("review_remarks");
                e.Property(x => x.ContinuesLeaveRequestId).HasColumnName("continues_leave_request_id");
            });
        }

        /// <summary>Columns written only by database triggers: EF Core reads them but never sends them.</summary>
        private static void DatabaseOwned(PropertyBuilder property)
        {
            property.Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
            property.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        }

        private static void MapReviewColumns<T>(EntityTypeBuilder<T> e) where T : class
        {
            e.Property<RequestStatus>("Status").HasColumnName("status").HasConversion<string>().HasMaxLength(10);
            e.Property<DateTime>("SubmittedAt").HasColumnName("submitted_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
            e.Property<int?>("AssignedReviewerId").HasColumnName("assigned_reviewer_id");
            e.Property<int?>("ReviewedBy").HasColumnName("reviewed_by");
            e.Property<DateTime?>("ReviewedAt").HasColumnName("reviewed_at");
            e.Property<string?>("ReviewRemarks").HasColumnName("review_remarks");
        }

        private static void MapTimeRangeRequest<T>(EntityTypeBuilder<T> e) where T : TimeRangeRequest
        {
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.StartAt).HasColumnName("start_at");
            e.Property(x => x.EndAt).HasColumnName("end_at");
            e.Property(x => x.Reason).HasColumnName("reason").IsRequired();
            MapReviewColumns(e);
            e.Ignore(x => x.WorkDate);
            e.Ignore(x => x.RequestedMinutes);
            e.Ignore(x => x.RequestedHours);

            e.HasOne(x => x.Employee).WithMany()
                .HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AssignedReviewer).WithMany()
                .HasForeignKey(x => x.AssignedReviewerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Reviewer).WithMany()
                .HasForeignKey(x => x.ReviewedBy).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
