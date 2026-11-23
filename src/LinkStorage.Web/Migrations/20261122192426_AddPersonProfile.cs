using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LinkStorage.Web.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_People_Name",
                table: "People");

            migrationBuilder.AddColumn<int>(
                name: "BicepsCm",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "BodyFatPercent",
                table: "People",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ChestCm",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DateOfBirth",
                table: "People",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FirstName",
                table: "People",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "HeightCm",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HipsCm",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastName",
                table: "People",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "WaistCm",
                table: "People",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "WeightKg",
                table: "People",
                type: "REAL",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE People
                SET FirstName = CASE WHEN instr(Name, ' ') > 0
                        THEN substr(Name, 1, instr(Name, ' ') - 1) ELSE Name END,
                    LastName = CASE WHEN instr(Name, ' ') > 0
                        THEN ltrim(substr(Name, instr(Name, ' ')), ' ') ELSE '' END;
                """);

            migrationBuilder.Sql("ALTER TABLE People DROP COLUMN Name;");

            migrationBuilder.CreateIndex(
                name: "IX_People_LastName_FirstName",
                table: "People",
                columns: new[] { "LastName", "FirstName" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_People_LastName_FirstName",
                table: "People");

            migrationBuilder.DropColumn(
                name: "BicepsCm",
                table: "People");

            migrationBuilder.DropColumn(
                name: "BodyFatPercent",
                table: "People");

            migrationBuilder.DropColumn(
                name: "ChestCm",
                table: "People");

            migrationBuilder.DropColumn(
                name: "DateOfBirth",
                table: "People");

            migrationBuilder.DropColumn(
                name: "FirstName",
                table: "People");

            migrationBuilder.DropColumn(
                name: "HeightCm",
                table: "People");

            migrationBuilder.DropColumn(
                name: "HipsCm",
                table: "People");

            migrationBuilder.DropColumn(
                name: "LastName",
                table: "People");

            migrationBuilder.DropColumn(
                name: "WaistCm",
                table: "People");

            migrationBuilder.DropColumn(
                name: "WeightKg",
                table: "People");

            migrationBuilder.Sql("ALTER TABLE People ADD COLUMN Name TEXT NOT NULL DEFAULT '';");

            migrationBuilder.Sql("""
                UPDATE People
                SET Name = trim(FirstName || ' ' || LastName);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_People_Name",
                table: "People",
                column: "Name",
                unique: true);
        }
    }
}
