using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ROKA_Employee_Management.Migrations
{
    /// <inheritdoc />
    public partial class PendingModelChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeRequests_LeaveTypes_LeaveTypeId",
                table: "EmployeeRequests");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeRequests_EmployeeId",
                table: "EmployeeRequests");

            migrationBuilder.AlterColumn<decimal>(
                name: "AnnualDays",
                table: "LeaveTypes",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)");

            migrationBuilder.AddColumn<string>(
                name: "PolicyNote",
                table: "LeaveTypes",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DailyRate",
                table: "Employees",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 800m);

            migrationBuilder.AlterColumn<string>(
                name: "Type",
                table: "EmployeeRequests",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "EmployeeRequests",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<decimal>(
                name: "Hours",
                table: "EmployeeRequests",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Days",
                table: "EmployeeRequests",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldNullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Allowance",
                table: "EmployeeRequests",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentFileName",
                table: "EmployeeRequests",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentStoredName",
                table: "EmployeeRequests",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.Sql(@"
SET IDENTITY_INSERT [LeaveTypes] ON;
MERGE INTO [LeaveTypes] AS target
USING (VALUES
    (1, N'Vacation Leave', 15.0, N'Expires Dec 31, {year}'),
    (2, N'Sick Leave', 5.0, N'No rollover'),
    (3, N'Emergency Leave', 3.0, N'Unused days reset')
) AS source ([Id], [Name], [AnnualDays], [PolicyNote])
ON target.[Id] = source.[Id]
WHEN MATCHED THEN UPDATE SET
    target.[Name] = source.[Name],
    target.[AnnualDays] = source.[AnnualDays],
    target.[PolicyNote] = source.[PolicyNote]
WHEN NOT MATCHED THEN INSERT ([Id], [Name], [AnnualDays], [PolicyNote])
VALUES (source.[Id], source.[Name], source.[AnnualDays], source.[PolicyNote]);
SET IDENTITY_INSERT [LeaveTypes] OFF;");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveTypes_Name",
                table: "LeaveTypes",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Employees_Email",
                table: "Employees",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeRequests_EmployeeId_StartDate",
                table: "EmployeeRequests",
                columns: new[] { "EmployeeId", "StartDate" });

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeRequests_LeaveTypes_LeaveTypeId",
                table: "EmployeeRequests",
                column: "LeaveTypeId",
                principalTable: "LeaveTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeRequests_LeaveTypes_LeaveTypeId",
                table: "EmployeeRequests");

            migrationBuilder.DropIndex(
                name: "IX_LeaveTypes_Name",
                table: "LeaveTypes");

            migrationBuilder.DropIndex(
                name: "IX_Employees_Email",
                table: "Employees");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeRequests_EmployeeId_StartDate",
                table: "EmployeeRequests");

            migrationBuilder.DeleteData(
                table: "LeaveTypes",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "LeaveTypes",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "LeaveTypes",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DropColumn(
                name: "PolicyNote",
                table: "LeaveTypes");

            migrationBuilder.DropColumn(
                name: "DailyRate",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Allowance",
                table: "EmployeeRequests");

            migrationBuilder.DropColumn(
                name: "AttachmentFileName",
                table: "EmployeeRequests");

            migrationBuilder.DropColumn(
                name: "AttachmentStoredName",
                table: "EmployeeRequests");

            migrationBuilder.AlterColumn<decimal>(
                name: "AnnualDays",
                table: "LeaveTypes",
                type: "decimal(18,2)",
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2);

            migrationBuilder.AlterColumn<int>(
                name: "Type",
                table: "EmployeeRequests",
                type: "int",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<int>(
                name: "Status",
                table: "EmployeeRequests",
                type: "int",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<decimal>(
                name: "Hours",
                table: "EmployeeRequests",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Days",
                table: "EmployeeRequests",
                type: "decimal(18,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeRequests_EmployeeId",
                table: "EmployeeRequests",
                column: "EmployeeId");

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeRequests_LeaveTypes_LeaveTypeId",
                table: "EmployeeRequests",
                column: "LeaveTypeId",
                principalTable: "LeaveTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
