using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.AIOCR.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class KnowledgeInactiveReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "inactive_reason",
                table: "knowledge_documents",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // KB-STALE-02: trước đây không lưu lý do. Nguồn "Thủ tục (đồng bộ)" đang ngừng coi như do thủ tục bị ẩn
            // (KB-STALE-01) để Đồng bộ bật lại được khi thủ tục công khai lại; nguồn khác đang ngừng coi là tắt tay.
            migrationBuilder.Sql("UPDATE knowledge_documents SET inactive_reason = CASE WHEN source_type = 'PROCEDURE' THEN 'PROCEDURE_UNPUBLISHED' ELSE 'MANUAL' END WHERE NOT is_active AND inactive_reason IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "inactive_reason",
                table: "knowledge_documents");
        }
    }
}
