using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LibraryApi.Migrations
{
    /// <inheritdoc />
    public partial class EnforceUniqueUserEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [Users]
                    WHERE DATALENGTH(LTRIM(RTRIM([Email]))) > 640
                       OR LEN(LTRIM(RTRIM([Email]))) = 0
                )
                BEGIN
                    THROW 50001, 'Review blank or overlong user emails before applying this migration.', 1;
                END;

                IF EXISTS (
                    SELECT LOWER(LTRIM(RTRIM([Email])))
                    FROM [Users]
                    GROUP BY LOWER(LTRIM(RTRIM([Email])))
                    HAVING COUNT(*) > 1
                )
                BEGIN
                    THROW 50002, 'Resolve duplicate user emails before applying this migration.', 1;
                END;

                UPDATE [Users] SET [Email] = LOWER(LTRIM(RTRIM([Email])));
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "nvarchar(320)",
                maxLength: 320,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(320)",
                oldMaxLength: 320);
        }
    }
}
