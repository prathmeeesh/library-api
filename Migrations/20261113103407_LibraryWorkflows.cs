using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LibraryApi.Migrations
{
    /// <inheritdoc />
    public partial class LibraryWorkflows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Never infer legacy lending state or silently truncate existing catalogue text.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [BorrowRecords]) OR EXISTS (SELECT 1 FROM [Books] WHERE [IsBorrowed] = 1)
                    THROW 50003, 'Legacy lending state requires reviewed reconciliation before this migration.', 1;
                IF EXISTS (SELECT 1 FROM [Books] WHERE DATALENGTH([Title]) > 400 OR DATALENGTH([Author]) > 400
                    OR LEN(LTRIM(RTRIM([Title]))) = 0 OR LEN(LTRIM(RTRIM([Author]))) = 0)
                    THROW 50004, 'Review book titles and authors before applying length constraints.', 1;
                """);
            migrationBuilder.AddColumn<DateTime>(
                name: "DueDate",
                table: "BorrowRecords",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "ReturnedAt",
                table: "BorrowRecords",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Title",
                table: "Books",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "Author",
                table: "Books",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Books",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "General");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Books",
                type: "nvarchar(1500)",
                maxLength: 1500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "Books",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "Version",
                table: "Books",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql("UPDATE [Books] SET [Version] = NEWID();");

            migrationBuilder.CreateIndex(
                name: "IX_BorrowRecords_BookId",
                table: "BorrowRecords",
                column: "BookId",
                unique: true,
                filter: "[ReturnedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BorrowRecords_UserId_BorrowDate",
                table: "BorrowRecords",
                columns: new[] { "UserId", "BorrowDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_BorrowRecords_DueDate",
                table: "BorrowRecords",
                sql: "[DueDate] >= [BorrowDate]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_BorrowRecords_ReturnedAt",
                table: "BorrowRecords",
                sql: "[ReturnedAt] IS NULL OR [ReturnedAt] >= [BorrowDate]");

            migrationBuilder.CreateIndex(
                name: "IX_Books_IsArchived_Category",
                table: "Books",
                columns: new[] { "IsArchived", "Category" });

            migrationBuilder.AddForeignKey(
                name: "FK_BorrowRecords_Books_BookId",
                table: "BorrowRecords",
                column: "BookId",
                principalTable: "Books",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BorrowRecords_Users_UserId",
                table: "BorrowRecords",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BorrowRecords_Books_BookId",
                table: "BorrowRecords");

            migrationBuilder.DropForeignKey(
                name: "FK_BorrowRecords_Users_UserId",
                table: "BorrowRecords");

            migrationBuilder.DropIndex(
                name: "IX_BorrowRecords_BookId",
                table: "BorrowRecords");

            migrationBuilder.DropIndex(
                name: "IX_BorrowRecords_UserId_BorrowDate",
                table: "BorrowRecords");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BorrowRecords_DueDate",
                table: "BorrowRecords");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BorrowRecords_ReturnedAt",
                table: "BorrowRecords");

            migrationBuilder.DropIndex(
                name: "IX_Books_IsArchived_Category",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "BorrowRecords");

            migrationBuilder.DropColumn(
                name: "ReturnedAt",
                table: "BorrowRecords");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Books");

            migrationBuilder.AlterColumn<string>(
                name: "Title",
                table: "Books",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "Author",
                table: "Books",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);
        }
    }
}
