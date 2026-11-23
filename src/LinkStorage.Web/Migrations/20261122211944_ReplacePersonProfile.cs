using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LinkStorage.Web.Migrations
{
    /// <inheritdoc />
    public partial class ReplacePersonProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "BirthDate",
                table: "People",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BirthPlace",
                table: "People",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Citizenship",
                table: "People",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DeathDate",
                table: "People",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MiddleName",
                table: "People",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Nationality",
                table: "People",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Profile",
                table: "People",
                type: "TEXT",
                nullable: false,
                defaultValue: "{\"Professions\":\"{}\"}");

            migrationBuilder.Sql("""
                UPDATE People
                SET BirthDate = DateOfBirth,
                    Profile = json_object('Professions', CAST(
                        CASE WHEN HeightCm IS NOT NULL OR WeightKg IS NOT NULL OR ChestCm IS NOT NULL
                               OR WaistCm IS NOT NULL OR HipsCm IS NOT NULL OR BicepsCm IS NOT NULL
                               OR BodyFatPercent IS NOT NULL
                             THEN json_object('athlete', json_object(
                                 'height', coalesce(cast(HeightCm AS TEXT), ''),
                                 'weight', coalesce(cast(WeightKg AS TEXT), ''),
                                 'sport', 'unspecified',
                                 'chest', coalesce(cast(ChestCm AS TEXT), ''),
                                 'waist', coalesce(cast(WaistCm AS TEXT), ''),
                                 'hips', coalesce(cast(HipsCm AS TEXT), ''),
                                 'biceps', coalesce(cast(BicepsCm AS TEXT), ''),
                                 'bodyFatPercent', coalesce(cast(BodyFatPercent AS TEXT), '')))
                             ELSE json('{}')
                        END AS TEXT) || '');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_People_FirstName",
                table: "People",
                column: "FirstName");

            foreach (var column in new[]
            {
                "BicepsCm", "BodyFatPercent", "ChestCm", "DateOfBirth",
                "HeightCm", "HipsCm", "WaistCm", "WeightKg"
            })
            {
                migrationBuilder.Sql($"ALTER TABLE People DROP COLUMN {column};");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_People_FirstName", table: "People");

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
                SET DateOfBirth = BirthDate,
                    BicepsCm = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.biceps'), '') AS INTEGER),
                    BodyFatPercent = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.bodyFatPercent'), '') AS REAL),
                    ChestCm = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.chest'), '') AS INTEGER),
                    HeightCm = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.height'), '') AS INTEGER),
                    HipsCm = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.hips'), '') AS INTEGER),
                    WaistCm = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.waist'), '') AS INTEGER),
                    WeightKg = CAST(nullif(json_extract(json_extract(Profile, '$.Professions'), '$.athlete.weight'), '') AS REAL);
                """);

            foreach (var column in new[]
            {
                "BirthDate", "BirthPlace", "Citizenship", "DeathDate",
                "MiddleName", "Nationality", "Profile"
            })
            {
                migrationBuilder.Sql($"ALTER TABLE People DROP COLUMN {column};");
            }
        }
    }
}
