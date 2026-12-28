using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class ImmutableFinanceModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentInbox_Merchant_EventId",
                table: "PaymentInbox");

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "PaymentInbox",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Merchant",
                table: "FeeEntries",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "FeeEntries",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentInbox_Merchant_Mode_EventId",
                table: "PaymentInbox",
                columns: new[] { "Merchant", "Mode", "EventId" },
                unique: true);
            migrationBuilder.Sql("""
                UPDATE "PaymentInbox" SET "Mode"='test';
                UPDATE "FeeEntries" SET "Mode"=CASE WHEN "Evidence"='Razorpay test' THEN 'test' ELSE 'manual' END;
                UPDATE "FeeEntries" SET "Merchant"=split_part("UniqueKey",':',3) WHERE "Mode"='test' AND "UniqueKey" LIKE 'razorpay:test:acc_%';
                CREATE FUNCTION followup_finance_identity_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW."CompanyId" IS DISTINCT FROM OLD."CompanyId" OR NEW."Mode" IS DISTINCT FROM OLD."Mode" OR NEW."Merchant" IS DISTINCT FROM OLD."Merchant" THEN
                        RAISE EXCEPTION 'Financial tenant, merchant and mode are immutable';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER fee_entry_identity BEFORE UPDATE ON "FeeEntries" FOR EACH ROW EXECUTE FUNCTION followup_finance_identity_immutable();
                CREATE TRIGGER fee_link_identity BEFORE UPDATE ON "FeeLinks" FOR EACH ROW EXECUTE FUNCTION followup_finance_identity_immutable();
                CREATE TRIGGER payment_inbox_identity BEFORE UPDATE ON "PaymentInbox" FOR EACH ROW EXECUTE FUNCTION followup_finance_identity_immutable();
                ALTER TABLE "FeeEntries" ADD CONSTRAINT fee_entry_mode CHECK ("Mode" IN ('manual','test','live'));
                ALTER TABLE "PaymentInbox" ADD CONSTRAINT payment_inbox_mode CHECK ("Mode" IN ('test','live'));
                ALTER TABLE "FeeLinks" ADD CONSTRAINT fee_link_mode CHECK ("Mode" IN ('test','live'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER fee_entry_identity ON "FeeEntries";
                DROP TRIGGER fee_link_identity ON "FeeLinks";
                DROP TRIGGER payment_inbox_identity ON "PaymentInbox";
                DROP FUNCTION followup_finance_identity_immutable();
                ALTER TABLE "FeeEntries" DROP CONSTRAINT fee_entry_mode;
                ALTER TABLE "PaymentInbox" DROP CONSTRAINT payment_inbox_mode;
                ALTER TABLE "FeeLinks" DROP CONSTRAINT fee_link_mode;
                """);
            migrationBuilder.DropIndex(
                name: "IX_PaymentInbox_Merchant_Mode_EventId",
                table: "PaymentInbox");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "PaymentInbox");

            migrationBuilder.DropColumn(
                name: "Merchant",
                table: "FeeEntries");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "FeeEntries");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentInbox_Merchant_EventId",
                table: "PaymentInbox",
                columns: new[] { "Merchant", "EventId" },
                unique: true);
        }
    }
}
