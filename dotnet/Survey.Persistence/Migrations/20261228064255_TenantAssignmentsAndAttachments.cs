using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Survey.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantAssignmentsAndAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Surveys_ApplicationId",
                table: "Surveys");

            migrationBuilder.AddColumn<string>(
                name: "TenantId",
                table: "Surveys",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "OrganizationId",
                table: "SurveyResponses",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<string>(
                name: "OrganizationId",
                table: "SurveyResponseDrafts",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.CreateTable(
                name: "SurveyAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    OrganizationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    AssignedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AssignedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresUtcTicks = table.Column<long>(type: "bigint", nullable: true),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SurveyAssignments", x => x.Id);
                    table.CheckConstraint("CK_SurveyAssignments_OneTarget", "([UserId] IS NULL AND [OrganizationId] IS NOT NULL) OR ([UserId] IS NOT NULL AND [OrganizationId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_SurveyAssignments_SurveyVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SurveyVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SurveyFiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OrganizationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Latin1_General_100_BIN2"),
                    QuestionKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    OriginalFileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SizeBytes = table.Column<int>(type: "int", nullable: false),
                    Sha256 = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                    Scanned = table.Column<bool>(type: "bit", nullable: false),
                    UploadedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    CollectAfterUtc = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SurveyFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SurveyFiles_SurveyVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "SurveyVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Surveys_ApplicationId_TenantId",
                table: "Surveys",
                columns: new[] { "ApplicationId", "TenantId" });

            migrationBuilder.CreateIndex(
                name: "IX_SurveyAssignments_VersionId",
                table: "SurveyAssignments",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyAssignments_VersionId_OrganizationId",
                table: "SurveyAssignments",
                columns: new[] { "VersionId", "OrganizationId" },
                unique: true,
                filter: "[OrganizationId] IS NOT NULL AND [RevokedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyAssignments_VersionId_UserId",
                table: "SurveyAssignments",
                columns: new[] { "VersionId", "UserId" },
                unique: true,
                filter: "[UserId] IS NOT NULL AND [RevokedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyFiles_CollectAfterUtc",
                table: "SurveyFiles",
                column: "CollectAfterUtc");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyFiles_VersionId_SubjectId",
                table: "SurveyFiles",
                columns: new[] { "VersionId", "SubjectId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SurveyAssignments");

            migrationBuilder.DropTable(
                name: "SurveyFiles");

            migrationBuilder.DropIndex(
                name: "IX_Surveys_ApplicationId_TenantId",
                table: "Surveys");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Surveys");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "SurveyResponses");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "SurveyResponseDrafts");

            migrationBuilder.CreateIndex(
                name: "IX_Surveys_ApplicationId",
                table: "Surveys",
                column: "ApplicationId");
        }
    }
}
