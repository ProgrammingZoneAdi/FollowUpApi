using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class WhatsAppManagedRefresh : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SyncAttempts",
                table: "WhatsAppAccounts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "SyncLease",
                table: "WhatsAppAccounts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncLeaseUntil",
                table: "WhatsAppAccounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncRetryAt",
                table: "WhatsAppAccounts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SyncAttempts",
                table: "WhatsAppAccounts");

            migrationBuilder.DropColumn(
                name: "SyncLease",
                table: "WhatsAppAccounts");

            migrationBuilder.DropColumn(
                name: "SyncLeaseUntil",
                table: "WhatsAppAccounts");

            migrationBuilder.DropColumn(
                name: "SyncRetryAt",
                table: "WhatsAppAccounts");
        }
    }
}
