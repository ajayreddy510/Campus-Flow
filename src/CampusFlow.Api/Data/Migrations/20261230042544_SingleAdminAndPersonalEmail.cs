using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CampusFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SingleAdminAndPersonalEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PersonalEmail",
                table: "Students",
                type: "text",
                nullable: true);

            // One admin, enforced by the database. Skipped rather than failing the start if a site already has more.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF (SELECT count(*) FROM "Users" WHERE "Role" = 'Admin') <= 1 THEN
                        CREATE UNIQUE INDEX "IX_Users_SingleAdmin" ON "Users" ("Role") WHERE "Role" = 'Admin';
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Users_SingleAdmin\";");

            migrationBuilder.DropColumn(
                name: "PersonalEmail",
                table: "Students");
        }
    }
}
