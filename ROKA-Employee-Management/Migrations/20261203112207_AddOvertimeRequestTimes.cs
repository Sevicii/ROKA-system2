using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ROKA_Employee_Management.Migrations
{
    /// <inheritdoc />
    public partial class AddOvertimeRequestTimes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeOnly>(
                name: "EndTime",
                table: "EmployeeRequests",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "StartTime",
                table: "EmployeeRequests",
                type: "time",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EndTime",
                table: "EmployeeRequests");

            migrationBuilder.DropColumn(
                name: "StartTime",
                table: "EmployeeRequests");
        }
    }
}
