using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aasu.GraduateApply.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class ConditionEvidenceLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Conditions_EvidenceDocumentId",
                table: "Conditions",
                column: "EvidenceDocumentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Conditions_Documents_EvidenceDocumentId",
                table: "Conditions",
                column: "EvidenceDocumentId",
                principalTable: "Documents",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Conditions_Documents_EvidenceDocumentId",
                table: "Conditions");

            migrationBuilder.DropIndex(
                name: "IX_Conditions_EvidenceDocumentId",
                table: "Conditions");
        }
    }
}
