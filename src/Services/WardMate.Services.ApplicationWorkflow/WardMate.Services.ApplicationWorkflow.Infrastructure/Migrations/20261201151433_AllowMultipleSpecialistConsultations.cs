using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WardMate.Services.ApplicationWorkflow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowMultipleSpecialistConsultations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_application_consultations_application_id_specialist_id",
                table: "application_consultations");

            migrationBuilder.CreateIndex(
                name: "ix_application_consultations_application_id_specialist_id",
                table: "application_consultations",
                columns: new[] { "application_id", "specialist_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_application_consultations_application_id_specialist_id",
                table: "application_consultations");

            migrationBuilder.CreateIndex(
                name: "ix_application_consultations_application_id_specialist_id",
                table: "application_consultations",
                columns: new[] { "application_id", "specialist_id" },
                unique: true,
                filter: "status <> 'CLOSED'");
        }
    }
}
