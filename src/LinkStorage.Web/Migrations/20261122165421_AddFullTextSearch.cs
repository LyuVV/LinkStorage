using Microsoft.EntityFrameworkCore.Migrations;

namespace LinkStorage.Web.Migrations;

/// <summary>
/// Adds an FTS5 external-content index over Links.Title and Links.Description.
/// Triggers keep the index in sync with EF Core writes.
/// </summary>
public partial class AddFullTextSearch : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE VIRTUAL TABLE LinkSearch USING fts5(
                Title,
                Description,
                content='Links',
                content_rowid='Id',
                tokenize='unicode61 remove_diacritics 2'
            );
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER LinkSearch_ai AFTER INSERT ON Links BEGIN
                INSERT INTO LinkSearch(rowid, Title, Description)
                VALUES (new.Id, new.Title, new.Description);
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER LinkSearch_ad AFTER DELETE ON Links BEGIN
                INSERT INTO LinkSearch(LinkSearch, rowid, Title, Description)
                VALUES ('delete', old.Id, old.Title, old.Description);
            END;
            """);

        migrationBuilder.Sql("""
            CREATE TRIGGER LinkSearch_au AFTER UPDATE ON Links BEGIN
                INSERT INTO LinkSearch(LinkSearch, rowid, Title, Description)
                VALUES ('delete', old.Id, old.Title, old.Description);
                INSERT INTO LinkSearch(rowid, Title, Description)
                VALUES (new.Id, new.Title, new.Description);
            END;
            """);

        migrationBuilder.Sql("""
            INSERT INTO LinkSearch(rowid, Title, Description)
            SELECT Id, Title, Description FROM Links;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS LinkSearch_ai;");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS LinkSearch_ad;");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS LinkSearch_au;");
        migrationBuilder.Sql("DROP TABLE IF EXISTS LinkSearch;");
    }
}
