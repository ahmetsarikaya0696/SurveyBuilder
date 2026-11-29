using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Survey.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VersionValidationRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RuleAssembly",
                table: "SurveyVersions",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RuleSource",
                table: "SurveyVersions",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RuleAssembly",
                table: "SurveyVersions");

            migrationBuilder.DropColumn(
                name: "RuleSource",
                table: "SurveyVersions");
        }
    }
}
