using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class ApplicantsAndSharedContacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Leads_CompanyId",
                table: "Leads");

            migrationBuilder.AddColumn<Guid>(
                name: "ApplicantId",
                table: "Leads",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ContactPointId",
                table: "Leads",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Applicants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    LegacyLeadId = table.Column<Guid>(type: "uuid", nullable: true),
                    MergedIntoId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    NeedsReview = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Applicants", x => x.Id);
                    table.UniqueConstraint("AK_Applicants_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.ForeignKey(
                        name: "FK_Applicants_Applicants_CompanyId_MergedIntoId",
                        columns: x => new { x.CompanyId, x.MergedIntoId },
                        principalTable: "Applicants",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Applicants_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ContactPoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RawValue = table.Column<string>(type: "text", nullable: false),
                    CanonicalValue = table.Column<string>(type: "text", nullable: true),
                    DefaultRegion = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactPoints", x => x.Id);
                    table.UniqueConstraint("AK_ContactPoints_CompanyId_Id", x => new { x.CompanyId, x.Id });
                    table.ForeignKey(
                        name: "FK_ContactPoints_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApplicantAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    MappingJson = table.Column<string>(type: "text", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicantAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicantAudits_Applicants_CompanyId_ApplicantId",
                        columns: x => new { x.CompanyId, x.ApplicantId },
                        principalTable: "Applicants",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApplicantAudits_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApplicantContacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactPointId = table.Column<Guid>(type: "uuid", nullable: false),
                    Relationship = table.Column<string>(type: "text", nullable: false),
                    RawValue = table.Column<string>(type: "text", nullable: false),
                    CreatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CompanyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicantContacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicantContacts_Applicants_CompanyId_ApplicantId",
                        columns: x => new { x.CompanyId, x.ApplicantId },
                        principalTable: "Applicants",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApplicantContacts_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicantContacts_ContactPoints_CompanyId_ContactPointId",
                        columns: x => new { x.CompanyId, x.ContactPointId },
                        principalTable: "ContactPoints",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Leads_CompanyId_ApplicantId",
                table: "Leads",
                columns: new[] { "CompanyId", "ApplicantId" });

            migrationBuilder.CreateIndex(
                name: "IX_Leads_CompanyId_ContactPointId",
                table: "Leads",
                columns: new[] { "CompanyId", "ContactPointId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicantAudits_CompanyId_ApplicantId",
                table: "ApplicantAudits",
                columns: new[] { "CompanyId", "ApplicantId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicantContacts_CompanyId_ApplicantId_ContactPointId",
                table: "ApplicantContacts",
                columns: new[] { "CompanyId", "ApplicantId", "ContactPointId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicantContacts_CompanyId_ContactPointId",
                table: "ApplicantContacts",
                columns: new[] { "CompanyId", "ContactPointId" });

            migrationBuilder.CreateIndex(
                name: "IX_Applicants_CompanyId_LegacyLeadId",
                table: "Applicants",
                columns: new[] { "CompanyId", "LegacyLeadId" },
                unique: true,
                filter: "\"LegacyLeadId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Applicants_CompanyId_MergedIntoId",
                table: "Applicants",
                columns: new[] { "CompanyId", "MergedIntoId" });

            migrationBuilder.CreateIndex(
                name: "IX_ContactPoints_CompanyId_CanonicalValue",
                table: "ContactPoints",
                columns: new[] { "CompanyId", "CanonicalValue" },
                unique: true,
                filter: "\"CanonicalValue\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Leads_Applicants_CompanyId_ApplicantId",
                table: "Leads",
                columns: new[] { "CompanyId", "ApplicantId" },
                principalTable: "Applicants",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Leads_ContactPoints_CompanyId_ContactPointId",
                table: "Leads",
                columns: new[] { "CompanyId", "ContactPointId" },
                principalTable: "ContactPoints",
                principalColumns: new[] { "CompanyId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Leads_Applicants_CompanyId_ApplicantId",
                table: "Leads");

            migrationBuilder.DropForeignKey(
                name: "FK_Leads_ContactPoints_CompanyId_ContactPointId",
                table: "Leads");

            migrationBuilder.DropTable(
                name: "ApplicantAudits");

            migrationBuilder.DropTable(
                name: "ApplicantContacts");

            migrationBuilder.DropTable(
                name: "Applicants");

            migrationBuilder.DropTable(
                name: "ContactPoints");

            migrationBuilder.DropIndex(
                name: "IX_Leads_CompanyId_ApplicantId",
                table: "Leads");

            migrationBuilder.DropIndex(
                name: "IX_Leads_CompanyId_ContactPointId",
                table: "Leads");

            migrationBuilder.DropColumn(
                name: "ApplicantId",
                table: "Leads");

            migrationBuilder.DropColumn(
                name: "ContactPointId",
                table: "Leads");

            migrationBuilder.CreateIndex(
                name: "IX_Leads_CompanyId",
                table: "Leads",
                column: "CompanyId");
        }
    }
}
