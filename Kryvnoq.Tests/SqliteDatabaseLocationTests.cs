using KryvnoqAPI.Data;
using Microsoft.Data.Sqlite;

namespace Kryvnoq.Tests;

public sealed class SqliteDatabaseLocationTests
{
    [Fact]
    public void DefaultDatabaseCopiesLegacyWalDataToUserDataAndPreservesOriginal()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kryvnoq-db-test-{Guid.NewGuid():N}");
        var contentRoot = Path.Combine(root, "api");
        var localDataRoot = Path.Combine(root, "local");
        Directory.CreateDirectory(contentRoot);
        var legacyPath = Path.Combine(contentRoot, "app.db");

        try
        {
            using (var legacy = new SqliteConnection(new SqliteConnectionStringBuilder
                   {
                       DataSource = legacyPath,
                       Pooling = false
                   }.ToString()))
            {
                legacy.Open();
                using var enableWal = legacy.CreateCommand();
                enableWal.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE Sample (Value TEXT NOT NULL); INSERT INTO Sample VALUES ('kept');";
                enableWal.ExecuteNonQuery();

                var connectionString = SqliteDatabaseLocation.ResolveDefaultConnectionString(contentRoot, localDataRoot);
                using var migrated = new SqliteConnection(connectionString);
                migrated.Open();
                using var read = migrated.CreateCommand();
                read.CommandText = "SELECT Value FROM Sample;";

                Assert.Equal("kept", read.ExecuteScalar());
            }

            Assert.True(File.Exists(legacyPath));
            Assert.True(File.Exists(Path.Combine(localDataRoot, "Kryvnoq", "API", "app.db")));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
