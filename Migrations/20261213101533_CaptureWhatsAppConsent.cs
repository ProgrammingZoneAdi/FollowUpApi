using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class CaptureWhatsAppConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowWhatsApp",
                table: "CaptureForms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppConsentText",
                table: "CaptureEvents",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "WhatsAppPermission",
                table: "CaptureEvents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppRecipient",
                table: "CaptureEvents",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "WhatsAppResult",
                table: "CaptureEvents",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowWhatsApp",
                table: "CaptureForms");

            migrationBuilder.DropColumn(
                name: "WhatsAppConsentText",
                table: "CaptureEvents");

            migrationBuilder.DropColumn(
                name: "WhatsAppPermission",
                table: "CaptureEvents");

            migrationBuilder.DropColumn(
                name: "WhatsAppRecipient",
                table: "CaptureEvents");

            migrationBuilder.DropColumn(
                name: "WhatsAppResult",
                table: "CaptureEvents");
        }
    }
}
