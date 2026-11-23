using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LinkStorage.Web.Migrations
{
    /// <inheritdoc />
    public partial class AddGenderAndLinkLanguage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Gender",
                table: "People",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                defaultValue: "unspecified");

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "Links",
                type: "TEXT",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Gender",
                table: "People");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "Links");
        }
    }
}
