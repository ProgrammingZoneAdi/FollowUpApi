using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class CounsellorWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LeadFollowUps_CompanyId",
                table: "LeadFollowUps");

            migrationBuilder.AddColumn<string>(
                name: "Outcome",
                table: "LeadFollowUps",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                table: "LeadFollowUps",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestKey",
                table: "LeadFollowUps",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LeadAssignmentEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LeadId = table.Column<Guid>(type: "uuid", nullable: false),
                    PreviousUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssignedUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "text", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeadAssignmentEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LeadAssignmentEvents_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeadFollowUps_CompanyId_RequestKey",
                table: "LeadFollowUps",
                columns: new[] { "CompanyId", "RequestKey" },
                unique: true,
                filter: "\"RequestKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LeadAssignmentEvents_CompanyId_LeadId_CreatedOn",
                table: "LeadAssignmentEvents",
                columns: new[] { "CompanyId", "LeadId", "CreatedOn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeadAssignmentEvents");

            migrationBuilder.DropIndex(
                name: "IX_LeadFollowUps_CompanyId_RequestKey",
                table: "LeadFollowUps");

            migrationBuilder.DropColumn(
                name: "Outcome",
                table: "LeadFollowUps");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                table: "LeadFollowUps");

            migrationBuilder.DropColumn(
                name: "RequestKey",
                table: "LeadFollowUps");

            migrationBuilder.CreateIndex(
                name: "IX_LeadFollowUps_CompanyId",
                table: "LeadFollowUps",
                column: "CompanyId");
        }
    }
}
