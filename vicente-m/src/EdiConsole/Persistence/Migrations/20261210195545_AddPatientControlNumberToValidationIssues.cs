using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EdiConsole.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPatientControlNumberToValidationIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PatientControlNumber",
                table: "ValidationIssues",
                type: "nvarchar(38)",
                maxLength: 38,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PatientControlNumber",
                table: "ValidationIssues");
        }
    }
}
