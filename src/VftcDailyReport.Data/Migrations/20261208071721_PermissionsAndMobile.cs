using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VftcDailyReport.Data.Migrations
{
    /// <inheritdoc />
    public partial class PermissionsAndMobile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Mobile",
                table: "Users",
                type: "varchar(15)",
                unicode: false,
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Permissions",
                table: "Users",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Mobile",
                table: "Users",
                column: "Mobile",
                unique: true,
                filter: "[Mobile] IS NOT NULL");

            // Everyone could see and download records before; the letter followed CanPrintLetter. Keep that as it was.
            migrationBuilder.Sql("""
                UPDATE [Users] SET [Permissions] =
                    CASE WHEN [CanPrintLetter] = 1 THEN N'["records.view","records.export","letter.print"]'
                         ELSE N'["records.view","records.export"]' END
                WHERE [Role] <> N'Admin';
                """);

            migrationBuilder.DropColumn(
                name: "CanPrintLetter",
                table: "Users");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Mobile",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Mobile",
                table: "Users");

            migrationBuilder.AddColumn<bool>(
                name: "CanPrintLetter",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("""UPDATE [Users] SET [CanPrintLetter] = CASE WHEN [Role] = N'Admin' OR [Permissions] LIKE N'%"letter.print"%' THEN 1 ELSE 0 END;""");

            migrationBuilder.DropColumn(
                name: "Permissions",
                table: "Users");
        }
    }
}
