using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LinkStorage.Web.Migrations
{
    /// <inheritdoc />
    public partial class UseUtcDateTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Model-only change: SQLite stores both DateTimeOffset and DateTime as TEXT,
            // so no schema operation is required. The snapshot is updated for future migrations.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
