using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Survey.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ApplicationId",
                table: "Surveys",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SurveyApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SurveyApplications", x => x.Id);
                });

            // Existing surveys cannot be assigned to X/Y implicitly. Quarantine them under
            // a disabled application until an operator explicitly assigns their ownership.
            migrationBuilder.InsertData(
                table: "SurveyApplications",
                columns: new[] { "Id", "Code", "Name", "IsEnabled" },
                values: new object[] { new Guid("11111111-1111-4111-8111-111111111111"), "LEGACY_UNASSIGNED", "Legacy surveys requiring ownership assignment", false });
            migrationBuilder.Sql("UPDATE [Surveys] SET [ApplicationId] = '11111111-1111-4111-8111-111111111111' WHERE [ApplicationId] IS NULL");
            migrationBuilder.AlterColumn<Guid>(
                name: "ApplicationId", table: "Surveys", type: "uniqueidentifier", nullable: false,
                oldClrType: typeof(Guid), oldType: "uniqueidentifier", oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Surveys_ApplicationId",
                table: "Surveys",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyApplications_Code",
                table: "SurveyApplications",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Surveys_SurveyApplications_ApplicationId",
                table: "Surveys",
                column: "ApplicationId",
                principalTable: "SurveyApplications",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Surveys_SurveyApplications_ApplicationId",
                table: "Surveys");

            migrationBuilder.DropTable(
                name: "SurveyApplications");

            migrationBuilder.DropIndex(
                name: "IX_Surveys_ApplicationId",
                table: "Surveys");

            migrationBuilder.DropColumn(
                name: "ApplicationId",
                table: "Surveys");
        }
    }
}
