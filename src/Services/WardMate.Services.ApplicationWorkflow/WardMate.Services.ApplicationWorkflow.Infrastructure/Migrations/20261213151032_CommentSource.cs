using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.ApplicationWorkflow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CommentSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "application_comments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "OFFICER");

            migrationBuilder.AddCheckConstraint(
                name: "ck_application_comments_source",
                table: "application_comments",
                sql: "source IN ('OFFICER','AI_SUGGESTION')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_application_comments_source",
                table: "application_comments");

            migrationBuilder.DropColumn(
                name: "source",
                table: "application_comments");
        }
    }
}
