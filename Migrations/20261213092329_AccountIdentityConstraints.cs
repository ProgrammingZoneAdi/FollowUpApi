using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FollowUpApi.Migrations
{
    /// <inheritdoc />
    public partial class AccountIdentityConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION followup_login_mobile(value text) RETURNS text
                LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
                  SELECT CASE WHEN length(d) = 10 THEN '91' || d
                    WHEN length(d) BETWEEN 11 AND 15 THEN d ELSE NULL END
                  FROM (SELECT regexp_replace(regexp_replace(value, '[^0-9]', '', 'g'), '^00', '') AS d) n;
                $$;
                -- Fail before constraints with deterministic row IDs, never credentials or silent merges.
                DO $$ DECLARE collisions text; BEGIN
                  SELECT string_agg(kind || ':' || ids, E'\n' ORDER BY kind, ids) INTO collisions FROM (
                    SELECT 'email' AS kind, string_agg("Id"::text, ',' ORDER BY "Id") AS ids FROM "AppUsers"
                      WHERE NULLIF(lower(btrim("Email")), '') IS NOT NULL GROUP BY lower(btrim("Email")) HAVING count(*) > 1
                    UNION ALL
                    SELECT 'mobile', string_agg("Id"::text, ',' ORDER BY "Id") FROM "AppUsers"
                      WHERE followup_login_mobile("Mobile") IS NOT NULL GROUP BY followup_login_mobile("Mobile") HAVING count(*) > 1
                    UNION ALL
                    SELECT 'membership', string_agg("Id"::text, ',' ORDER BY "Id") FROM "LinkCompanyUsers"
                      GROUP BY "CompanyId", "UserId" HAVING count(*) > 1
                  ) audit;
                  IF collisions IS NOT NULL THEN RAISE EXCEPTION 'Identity collision review required; migration rolled back. Row groups: %', collisions; END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(
                name: "IX_LinkCompanyUsers_CompanyId",
                table: "LinkCompanyUsers");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedEmail",
                table: "AppUsers",
                type: "text",
                nullable: true,
                computedColumnSql: "NULLIF(lower(btrim(\"Email\")), '')",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedMobile",
                table: "AppUsers",
                type: "text",
                nullable: true,
                computedColumnSql: "followup_login_mobile(\"Mobile\")",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_LinkCompanyUsers_CompanyId_UserId",
                table: "LinkCompanyUsers",
                columns: new[] { "CompanyId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_NormalizedEmail",
                table: "AppUsers",
                column: "NormalizedEmail",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_NormalizedMobile",
                table: "AppUsers",
                column: "NormalizedMobile",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LinkCompanyUsers_CompanyId_UserId",
                table: "LinkCompanyUsers");

            migrationBuilder.DropIndex(
                name: "IX_AppUsers_NormalizedEmail",
                table: "AppUsers");

            migrationBuilder.DropIndex(
                name: "IX_AppUsers_NormalizedMobile",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "NormalizedEmail",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "NormalizedMobile",
                table: "AppUsers");

            migrationBuilder.Sql("DROP FUNCTION followup_login_mobile(text);");

            migrationBuilder.CreateIndex(
                name: "IX_LinkCompanyUsers_CompanyId",
                table: "LinkCompanyUsers",
                column: "CompanyId");
        }
    }
}
