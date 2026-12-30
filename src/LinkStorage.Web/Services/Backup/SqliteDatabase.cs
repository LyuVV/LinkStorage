using Microsoft.Data.Sqlite;

namespace LinkStorage.Web.Services.Backup;

internal static class SqliteDatabase
{
    private static readonly string[] ContentTables =
        ["Links", "People", "ReadingLists", "LinkTypes", "Tags", "Topics"];

    public static async Task CreateSnapshotAsync(
        string connectionString,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var destinationBuilder = new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        await using var source = new SqliteConnection(connectionString);
        await source.OpenAsync(cancellationToken);
        await using var destination = new SqliteConnection(destinationBuilder.ToString());
        await destination.OpenAsync(cancellationToken);
        source.BackupDatabase(destination);
    }

    public static string ResolveDatabasePath(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (builder.Mode == SqliteOpenMode.Memory)
        {
            return string.Empty;
        }

        string dataSource = builder.DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) ||
            string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return Path.GetFullPath(dataSource);
    }

    public static async Task<bool> IsEmptyAsync(string connectionString, CancellationToken cancellationToken)
    {
        string path = ResolveDatabasePath(connectionString);
        if (path.Length == 0)
        {
            return false;
        }

        if (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            return true;
        }

        try
        {
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            foreach (string table in ContentTables)
            {
                await using var existsCommand = connection.CreateCommand();
                existsCommand.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
                existsCommand.Parameters.AddWithValue("$name", table);
                long exists = (long)(await existsCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
                if (exists == 0)
                {
                    continue;
                }

                await using var countCommand = connection.CreateCommand();
                countCommand.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
                long count = (long)(await countCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
                if (count > 0)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            return false;
        }
    }
}
