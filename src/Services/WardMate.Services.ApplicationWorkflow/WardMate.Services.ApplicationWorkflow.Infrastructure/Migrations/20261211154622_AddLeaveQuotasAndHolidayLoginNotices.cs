using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.ApplicationWorkflow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLeaveQuotasAndHolidayLoginNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "holiday_login_notices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    notified_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_holiday_login_notices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leave_allowance_policies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    ward_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    max_monthly_days = table.Column<double>(type: "double precision", nullable: false),
                    max_yearly_days = table.Column<double>(type: "double precision", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_allowance_policies", x => x.id);
                    table.CheckConstraint("ck_leave_allowance_bounds", "max_monthly_days >= 0 AND max_monthly_days <= 31 AND max_yearly_days >= max_monthly_days AND max_yearly_days <= 366");
                    table.CheckConstraint("ck_leave_allowance_year", "year BETWEEN 2000 AND 2100");
                });

            migrationBuilder.CreateIndex(
                name: "ux_holiday_login_notices_user_date",
                table: "holiday_login_notices",
                columns: new[] { "user_id", "notice_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_leave_allowance_global_year",
                table: "leave_allowance_policies",
                column: "year",
                unique: true,
                filter: "ward_code IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_leave_allowance_ward_year",
                table: "leave_allowance_policies",
                columns: new[] { "year", "ward_code" },
                unique: true,
                filter: "ward_code IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "holiday_login_notices");

            migrationBuilder.DropTable(
                name: "leave_allowance_policies");
        }
    }
}
