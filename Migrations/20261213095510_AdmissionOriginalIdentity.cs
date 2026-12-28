using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class AdmissionOriginalIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OriginalApplicantId",
                table: "Admissions",
                type: "uuid",
                nullable: true);
            migrationBuilder.Sql("UPDATE \"Admissions\" SET \"OriginalApplicantId\" = \"ApplicantId\" WHERE \"OriginalApplicantId\" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OriginalApplicantId",
                table: "Admissions");
        }
    }
}
