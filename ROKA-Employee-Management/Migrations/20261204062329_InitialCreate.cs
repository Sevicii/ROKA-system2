using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ROKA_Employee_Management.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "leave_types",
                columns: table => new
                {
                    leave_type_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    leave_type_name = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    description = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    is_paid = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    default_entitlement_days = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    is_active = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leave_types", x => x.leave_type_id);
                    table.CheckConstraint("ck_leave_types_default_days", "default_entitlement_days >= 0");
                    table.CheckConstraint("ck_leave_types_name_nonblank", "CHAR_LENGTH(TRIM(leave_type_name)) > 0");
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "audit_events",
                columns: table => new
                {
                    audit_event_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    actor_employee_id = table.Column<int>(type: "int", nullable: true),
                    event_type = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    entity_type = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    entity_id = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    occurred_at = table.Column<DateTime>(type: "datetime(6)", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP(6)"),
                    old_values = table.Column<string>(type: "json", nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    new_values = table.Column<string>(type: "json", nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    reason = table.Column<string>(type: "text", nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_events", x => x.audit_event_id);
                    table.CheckConstraint("ck_audit_events_entity_id_nonblank", "CHAR_LENGTH(TRIM(entity_id)) > 0");
                    table.CheckConstraint("ck_audit_events_entity_type_nonblank", "CHAR_LENGTH(TRIM(entity_type)) > 0");
                    table.CheckConstraint("ck_audit_events_type_nonblank", "CHAR_LENGTH(TRIM(event_type)) > 0");
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "departments",
                columns: table => new
                {
                    department_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    department_name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    description = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    is_active = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true),
                    fallback_manager_id = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_departments", x => x.department_id);
                    table.CheckConstraint("ck_departments_name_nonblank", "CHAR_LENGTH(TRIM(department_name)) > 0");
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "employees",
                columns: table => new
                {
                    employee_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    employee_no = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    department_id = table.Column<int>(type: "int", nullable: false),
                    manager_id = table.Column<int>(type: "int", nullable: true),
                    first_name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    last_name = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    job_title = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    wage_per_day = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    employment_type = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    hire_date = table.Column<DateOnly>(type: "date", nullable: false),
                    employment_status = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, defaultValue: "Active", collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    access_role = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, defaultValue: "Employee", collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    review_available = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employees", x => x.employee_id);
                    table.CheckConstraint("ck_employees_email_nonblank", "CHAR_LENGTH(TRIM(email)) > 0");
                    table.CheckConstraint("ck_employees_first_nonblank", "CHAR_LENGTH(TRIM(first_name)) > 0");
                    table.CheckConstraint("ck_employees_last_nonblank", "CHAR_LENGTH(TRIM(last_name)) > 0");
                    table.CheckConstraint("ck_employees_no_nonblank", "CHAR_LENGTH(TRIM(employee_no)) > 0");
                    table.CheckConstraint("ck_employees_role", "access_role IN ('Employee', 'Manager', 'Admin', 'Super Admin')");
                    table.CheckConstraint("ck_employees_status", "employment_status IN ('Active', 'Inactive')");
                    table.CheckConstraint("ck_employees_title_nonblank", "CHAR_LENGTH(TRIM(job_title)) > 0");
                    table.CheckConstraint("ck_employees_type_nonblank", "CHAR_LENGTH(TRIM(employment_type)) > 0");
                    table.CheckConstraint("ck_employees_wage", "wage_per_day >= 0");
                    table.ForeignKey(
                        name: "FK_employees_departments_department_id",
                        column: x => x.department_id,
                        principalTable: "departments",
                        principalColumn: "department_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employees_employees_manager_id",
                        column: x => x.manager_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "employee_leave_balances",
                columns: table => new
                {
                    employee_id = table.Column<int>(type: "int", nullable: false),
                    leave_type_id = table.Column<int>(type: "int", nullable: false),
                    balance_year = table.Column<short>(type: "smallint", nullable: false),
                    entitlement_days = table.Column<int>(type: "int", nullable: false),
                    carryover_days = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    adjustment_days = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    approved_days = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_leave_balances", x => new { x.employee_id, x.leave_type_id, x.balance_year });
                    table.CheckConstraint("ck_balances_approved", "approved_days >= 0");
                    table.CheckConstraint("ck_balances_carryover", "carryover_days >= 0");
                    table.CheckConstraint("ck_balances_entitlement", "entitlement_days >= 0");
                    table.CheckConstraint("ck_balances_remaining", "entitlement_days + carryover_days + adjustment_days - approved_days >= 0");
                    table.CheckConstraint("ck_balances_total", "entitlement_days + carryover_days + adjustment_days >= 0");
                    table.CheckConstraint("ck_balances_year", "balance_year BETWEEN 2000 AND 2999");
                    table.ForeignKey(
                        name: "FK_employee_leave_balances_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_leave_balances_leave_types_leave_type_id",
                        column: x => x.leave_type_id,
                        principalTable: "leave_types",
                        principalColumn: "leave_type_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "overtime_requests",
                columns: table => new
                {
                    overtime_request_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    employee_id = table.Column<int>(type: "int", nullable: false),
                    start_at = table.Column<DateTime>(type: "datetime", nullable: false),
                    end_at = table.Column<DateTime>(type: "datetime", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, defaultValue: "Pending", collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    submitted_at = table.Column<DateTime>(type: "datetime", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    assigned_reviewer_id = table.Column<int>(type: "int", nullable: true),
                    reviewed_by = table.Column<int>(type: "int", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "datetime", nullable: true),
                    review_remarks = table.Column<string>(type: "text", nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_overtime_requests", x => x.overtime_request_id);
                    table.CheckConstraint("ck_overtime_requests_decision", "(status = 'Pending' AND reviewed_by IS NULL AND reviewed_at IS NULL) OR (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)");
                    table.CheckConstraint("ck_overtime_requests_interval", "end_at > start_at");
                    table.CheckConstraint("ck_overtime_requests_no_self_assign", "assigned_reviewer_id IS NULL OR assigned_reviewer_id <> employee_id");
                    table.CheckConstraint("ck_overtime_requests_no_self_review", "reviewed_by IS NULL OR reviewed_by <> employee_id");
                    table.CheckConstraint("ck_overtime_requests_reason", "CHAR_LENGTH(TRIM(reason)) > 0");
                    table.CheckConstraint("ck_overtime_requests_reject_remarks", "status <> 'Rejected' OR (review_remarks IS NOT NULL AND CHAR_LENGTH(TRIM(review_remarks)) > 0)");
                    table.CheckConstraint("ck_overtime_requests_status", "status IN ('Pending', 'Approved', 'Rejected')");
                    table.CheckConstraint("ck_overtime_requests_whole_minutes", "SECOND(start_at) = 0 AND SECOND(end_at) = 0");
                    table.ForeignKey(
                        name: "FK_overtime_requests_employees_assigned_reviewer_id",
                        column: x => x.assigned_reviewer_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_overtime_requests_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_overtime_requests_employees_reviewed_by",
                        column: x => x.reviewed_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "undertime_requests",
                columns: table => new
                {
                    undertime_request_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    employee_id = table.Column<int>(type: "int", nullable: false),
                    start_at = table.Column<DateTime>(type: "datetime", nullable: false),
                    end_at = table.Column<DateTime>(type: "datetime", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, defaultValue: "Pending", collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    submitted_at = table.Column<DateTime>(type: "datetime", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    assigned_reviewer_id = table.Column<int>(type: "int", nullable: true),
                    reviewed_by = table.Column<int>(type: "int", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "datetime", nullable: true),
                    review_remarks = table.Column<string>(type: "text", nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_undertime_requests", x => x.undertime_request_id);
                    table.CheckConstraint("ck_undertime_requests_decision", "(status = 'Pending' AND reviewed_by IS NULL AND reviewed_at IS NULL) OR (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)");
                    table.CheckConstraint("ck_undertime_requests_interval", "end_at > start_at");
                    table.CheckConstraint("ck_undertime_requests_no_self_assign", "assigned_reviewer_id IS NULL OR assigned_reviewer_id <> employee_id");
                    table.CheckConstraint("ck_undertime_requests_no_self_review", "reviewed_by IS NULL OR reviewed_by <> employee_id");
                    table.CheckConstraint("ck_undertime_requests_reason", "CHAR_LENGTH(TRIM(reason)) > 0");
                    table.CheckConstraint("ck_undertime_requests_reject_remarks", "status <> 'Rejected' OR (review_remarks IS NOT NULL AND CHAR_LENGTH(TRIM(review_remarks)) > 0)");
                    table.CheckConstraint("ck_undertime_requests_status", "status IN ('Pending', 'Approved', 'Rejected')");
                    table.CheckConstraint("ck_undertime_requests_whole_minutes", "SECOND(start_at) = 0 AND SECOND(end_at) = 0");
                    table.ForeignKey(
                        name: "FK_undertime_requests_employees_assigned_reviewer_id",
                        column: x => x.assigned_reviewer_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_undertime_requests_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_undertime_requests_employees_reviewed_by",
                        column: x => x.reviewed_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "user_accounts",
                columns: table => new
                {
                    user_account_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    employee_id = table.Column<int>(type: "int", nullable: false),
                    login_email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    password_hash = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    account_status = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, defaultValue: "Inactive", collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_by_employee_id = table.Column<int>(type: "int", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_accounts", x => x.user_account_id);
                    table.CheckConstraint("ck_user_accounts_hash_nonblank", "CHAR_LENGTH(TRIM(password_hash)) > 0");
                    table.CheckConstraint("ck_user_accounts_login_nonblank", "CHAR_LENGTH(TRIM(login_email)) > 0");
                    table.CheckConstraint("ck_user_accounts_not_self_created", "created_by_employee_id IS NULL OR created_by_employee_id <> employee_id");
                    table.CheckConstraint("ck_user_accounts_status", "account_status IN ('Active', 'Inactive')");
                    table.ForeignKey(
                        name: "FK_user_accounts_employees_created_by_employee_id",
                        column: x => x.created_by_employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_user_accounts_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateTable(
                name: "leave_requests",
                columns: table => new
                {
                    leave_request_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    employee_id = table.Column<int>(type: "int", nullable: false),
                    leave_type_id = table.Column<int>(type: "int", nullable: false),
                    balance_year = table.Column<short>(type: "smallint", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    requested_days = table.Column<int>(type: "int", nullable: false, computedColumnSql: "DATEDIFF(end_date, start_date) + 1", stored: false),
                    wage_per_day_applied = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false, defaultValue: 0m),
                    leave_allowance = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, computedColumnSql: "requested_days * wage_per_day_applied", stored: false),
                    reason = table.Column<string>(type: "text", nullable: false, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, defaultValue: "Pending", collation: "utf8mb4_bin")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    submitted_at = table.Column<DateTime>(type: "datetime", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    assigned_reviewer_id = table.Column<int>(type: "int", nullable: true),
                    reviewed_by = table.Column<int>(type: "int", nullable: true),
                    reviewed_at = table.Column<DateTime>(type: "datetime", nullable: true),
                    review_remarks = table.Column<string>(type: "text", nullable: true, collation: "utf8mb4_0900_ai_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    continues_leave_request_id = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leave_requests", x => x.leave_request_id);
                    table.CheckConstraint("ck_leave_requests_dates", "end_date >= start_date");
                    table.CheckConstraint("ck_leave_requests_decision", "(status = 'Pending' AND reviewed_by IS NULL AND reviewed_at IS NULL) OR (status IN ('Approved', 'Rejected') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL)");
                    table.CheckConstraint("ck_leave_requests_no_self_assign", "assigned_reviewer_id IS NULL OR assigned_reviewer_id <> employee_id");
                    table.CheckConstraint("ck_leave_requests_no_self_review", "reviewed_by IS NULL OR reviewed_by <> employee_id");
                    table.CheckConstraint("ck_leave_requests_reason", "CHAR_LENGTH(TRIM(reason)) > 0");
                    table.CheckConstraint("ck_leave_requests_reject_remarks", "status <> 'Rejected' OR (review_remarks IS NOT NULL AND CHAR_LENGTH(TRIM(review_remarks)) > 0)");
                    table.CheckConstraint("ck_leave_requests_same_year", "YEAR(end_date) = YEAR(start_date)");
                    table.CheckConstraint("ck_leave_requests_segment_start", "continues_leave_request_id IS NULL OR (MONTH(start_date) = 1 AND DAYOFMONTH(start_date) = 1)");
                    table.CheckConstraint("ck_leave_requests_status", "status IN ('Pending', 'Approved', 'Rejected')");
                    table.CheckConstraint("ck_leave_requests_wage", "wage_per_day_applied >= 0");
                    table.CheckConstraint("ck_leave_requests_year", "balance_year = YEAR(start_date)");
                    table.ForeignKey(
                        name: "FK_leave_requests_employee_leave_balances_employee_id_leave_typ~",
                        columns: x => new { x.employee_id, x.leave_type_id, x.balance_year },
                        principalTable: "employee_leave_balances",
                        principalColumns: new[] { "employee_id", "leave_type_id", "balance_year" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leave_requests_employees_assigned_reviewer_id",
                        column: x => x.assigned_reviewer_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leave_requests_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leave_requests_employees_reviewed_by",
                        column: x => x.reviewed_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leave_requests_leave_requests_continues_leave_request_id",
                        column: x => x.continues_leave_request_id,
                        principalTable: "leave_requests",
                        principalColumn: "leave_request_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_leave_requests_leave_types_leave_type_id",
                        column: x => x.leave_type_id,
                        principalTable: "leave_types",
                        principalColumn: "leave_type_id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_ai_ci");

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_actor_employee_id",
                table: "audit_events",
                column: "actor_employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_entity",
                table: "audit_events",
                columns: new[] { "entity_type", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_events_occurred",
                table: "audit_events",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "IX_departments_department_name",
                table: "departments",
                column: "department_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_departments_fallback_manager_id",
                table: "departments",
                column: "fallback_manager_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_leave_balances_leave_type_id",
                table: "employee_leave_balances",
                column: "leave_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_employees_department_id",
                table: "employees",
                column: "department_id");

            migrationBuilder.CreateIndex(
                name: "IX_employees_email",
                table: "employees",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_employees_employee_no",
                table: "employees",
                column: "employee_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_employees_manager_id",
                table: "employees",
                column: "manager_id");

            migrationBuilder.CreateIndex(
                name: "ix_employees_role_status",
                table: "employees",
                columns: new[] { "access_role", "employment_status" });

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_assigned_reviewer_id",
                table: "leave_requests",
                column: "assigned_reviewer_id");

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_continues_leave_request_id",
                table: "leave_requests",
                column: "continues_leave_request_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_employee_dates",
                table: "leave_requests",
                columns: new[] { "employee_id", "start_date", "end_date" });

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_employee_id_leave_type_id_balance_year",
                table: "leave_requests",
                columns: new[] { "employee_id", "leave_type_id", "balance_year" });

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_leave_type_id",
                table: "leave_requests",
                column: "leave_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_requests_queue",
                table: "leave_requests",
                columns: new[] { "status", "assigned_reviewer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_leave_requests_reviewed_by",
                table: "leave_requests",
                column: "reviewed_by");

            migrationBuilder.CreateIndex(
                name: "IX_leave_types_leave_type_name",
                table: "leave_types",
                column: "leave_type_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_overtime_requests_assigned_reviewer_id",
                table: "overtime_requests",
                column: "assigned_reviewer_id");

            migrationBuilder.CreateIndex(
                name: "ix_overtime_requests_employee_time",
                table: "overtime_requests",
                columns: new[] { "employee_id", "start_at", "end_at" });

            migrationBuilder.CreateIndex(
                name: "ix_overtime_requests_queue",
                table: "overtime_requests",
                columns: new[] { "status", "assigned_reviewer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_overtime_requests_reviewed_by",
                table: "overtime_requests",
                column: "reviewed_by");

            migrationBuilder.CreateIndex(
                name: "IX_undertime_requests_assigned_reviewer_id",
                table: "undertime_requests",
                column: "assigned_reviewer_id");

            migrationBuilder.CreateIndex(
                name: "ix_undertime_requests_employee_time",
                table: "undertime_requests",
                columns: new[] { "employee_id", "start_at", "end_at" });

            migrationBuilder.CreateIndex(
                name: "ix_undertime_requests_queue",
                table: "undertime_requests",
                columns: new[] { "status", "assigned_reviewer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_undertime_requests_reviewed_by",
                table: "undertime_requests",
                column: "reviewed_by");

            migrationBuilder.CreateIndex(
                name: "IX_user_accounts_created_by_employee_id",
                table: "user_accounts",
                column: "created_by_employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_user_accounts_employee_id",
                table: "user_accounts",
                column: "employee_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_user_accounts_login_email",
                table: "user_accounts",
                column: "login_email",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_audit_events_employees_actor_employee_id",
                table: "audit_events",
                column: "actor_employee_id",
                principalTable: "employees",
                principalColumn: "employee_id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_departments_employees_fallback_manager_id",
                table: "departments",
                column: "fallback_manager_id",
                principalTable: "employees",
                principalColumn: "employee_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_departments_employees_fallback_manager_id",
                table: "departments");

            migrationBuilder.DropTable(
                name: "audit_events");

            migrationBuilder.DropTable(
                name: "leave_requests");

            migrationBuilder.DropTable(
                name: "overtime_requests");

            migrationBuilder.DropTable(
                name: "undertime_requests");

            migrationBuilder.DropTable(
                name: "user_accounts");

            migrationBuilder.DropTable(
                name: "employee_leave_balances");

            migrationBuilder.DropTable(
                name: "leave_types");

            migrationBuilder.DropTable(
                name: "employees");

            migrationBuilder.DropTable(
                name: "departments");
        }
    }
}
