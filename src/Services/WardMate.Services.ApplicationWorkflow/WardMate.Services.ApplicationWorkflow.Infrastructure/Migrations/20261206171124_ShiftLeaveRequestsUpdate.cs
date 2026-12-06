using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.ApplicationWorkflow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ShiftLeaveRequestsUpdate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ward_code",
                table: "officer_shift_change_requests",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "officer_shift_change_requests",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "officer_shift_change_requests",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "decision_reason",
                table: "officer_shift_change_requests",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "created_at_utc",
                table: "officer_shift_change_requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "leave_id",
                table: "officer_shift_change_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_officer_shift_change_requests_leave_id",
                table: "officer_shift_change_requests",
                column: "leave_id");

            migrationBuilder.AddForeignKey(
                name: "fk_officer_shift_change_requests_leaves_leave_id",
                table: "officer_shift_change_requests",
                column: "leave_id",
                principalTable: "officer_leaves",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_officer_shift_change_requests_leaves_leave_id",
                table: "officer_shift_change_requests");

            migrationBuilder.DropIndex(
                name: "ix_officer_shift_change_requests_leave_id",
                table: "officer_shift_change_requests");

            migrationBuilder.DropColumn(
                name: "created_at_utc",
                table: "officer_shift_change_requests");

            migrationBuilder.DropColumn(
                name: "leave_id",
                table: "officer_shift_change_requests");

            migrationBuilder.AlterColumn<string>(
                name: "ward_code",
                table: "officer_shift_change_requests",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "officer_shift_change_requests",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "officer_shift_change_requests",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000);

            migrationBuilder.AlterColumn<string>(
                name: "decision_reason",
                table: "officer_shift_change_requests",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000,
                oldNullable: true);
        }
    }
}
