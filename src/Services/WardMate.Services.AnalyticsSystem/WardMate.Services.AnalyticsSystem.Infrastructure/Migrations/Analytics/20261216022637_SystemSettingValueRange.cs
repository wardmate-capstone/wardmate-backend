using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.AnalyticsSystem.Infrastructure.Migrations.Analytics
{
    /// <inheritdoc />
    public partial class SystemSettingValueRange : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_value",
                schema: "analytics",
                table: "system_settings");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_value",
                schema: "analytics",
                table: "system_settings",
                sql: "\"Value\" BETWEEN -1 AND 1000000");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_system_setting_value",
                schema: "analytics",
                table: "system_settings");

            migrationBuilder.AddCheckConstraint(
                name: "ck_system_setting_value",
                schema: "analytics",
                table: "system_settings",
                sql: "\"Value\" BETWEEN 1 AND 366");
        }
    }
}
