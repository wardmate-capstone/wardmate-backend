using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.ApplicationWorkflow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ShiftAutoCancelLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cancelled_by_closure_id",
                table: "officer_shifts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cancelled_by_leave_id",
                table: "officer_shifts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_officer_shifts_cancelled_by_closure_id",
                table: "officer_shifts",
                column: "cancelled_by_closure_id");

            migrationBuilder.CreateIndex(
                name: "ix_officer_shifts_cancelled_by_leave_id",
                table: "officer_shifts",
                column: "cancelled_by_leave_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_officer_shifts_cancelled_by_closure_id",
                table: "officer_shifts");

            migrationBuilder.DropIndex(
                name: "ix_officer_shifts_cancelled_by_leave_id",
                table: "officer_shifts");

            migrationBuilder.DropColumn(
                name: "cancelled_by_closure_id",
                table: "officer_shifts");

            migrationBuilder.DropColumn(
                name: "cancelled_by_leave_id",
                table: "officer_shifts");
        }
    }
}
