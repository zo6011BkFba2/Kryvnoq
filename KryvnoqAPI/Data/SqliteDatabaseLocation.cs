using Microsoft.Data.Sqlite;

namespace KryvnoqAPI.Data;

public static class SqliteDatabaseLocation
{
    public static string ResolveDefaultConnectionString(string contentRootPath, string localApplicationDataPath)
    {
        if (string.IsNullOrWhiteSpace(localApplicationDataPath))
            throw new InvalidOperationException("The platform did not provide a local application-data directory.");

        var dataDirectory = Path.Combine(localApplicationDataPath, "Kryvnoq", "API");
        Directory.CreateDirectory(dataDirectory);
        var databasePath = Path.Combine(dataDirectory, "app.db");
        var legacyPath = Path.Combine(contentRootPath, "app.db");

        // Copy with SQLite's backup API so committed data still in a legacy WAL file is included.
        if (!File.Exists(databasePath) && File.Exists(legacyPath))
            CopyLegacyDatabase(legacyPath, databasePath);

        return new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
    }

    private static void CopyLegacyDatabase(string legacyPath, string destinationPath)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = legacyPath,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString());
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Pooling = false
        }.ToString());

        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
    }
}
