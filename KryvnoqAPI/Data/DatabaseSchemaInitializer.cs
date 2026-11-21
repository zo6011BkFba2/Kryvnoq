using System.Data;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Data;

// Old databases created by EnsureCreatedAsync are not upgraded just because the EF model changes.
public static class DatabaseSchemaInitializer
{
    private static readonly (string Name, string Definition)[] AddedColumns =
    [
        ("PluginId", "TEXT NULL"),
        ("PluginName", "TEXT NULL"),
        ("Description", "TEXT NULL"),
        ("Evidence", "TEXT NULL"),
        ("Remediation", "TEXT NULL"),
        ("TriageNote", "TEXT NULL"),
        ("DeduplicationKey", "TEXT NOT NULL DEFAULT ''")
    ];

    // Apply additive, repeatable changes so startup preserves existing findings and local triage history.
    public static async Task EnsureCurrentAsync(AppDbContext database, CancellationToken cancellationToken = default)
    {
        // EnsureCreatedAsync only creates a new database; it does not migrate an existing one, so old installations need idempotent checks.
        var connection = database.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
            await database.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info('Vulnerabilities');";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    columns.Add(reader.GetString(1));
            }

            foreach (var (name, definition) in AddedColumns)
            {
                if (columns.Contains(name))
                    continue;

                await using var command = connection.CreateCommand();
                command.CommandText = $"ALTER TABLE \"Vulnerabilities\" ADD COLUMN \"{name}\" {definition};";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "UPDATE \"Vulnerabilities\" SET \"DeduplicationKey\" = 'legacy:' || \"ID\" WHERE \"DeduplicationKey\" = '';";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Vulnerabilities_DeduplicationKey\" ON \"Vulnerabilities\" (\"DeduplicationKey\");";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    CREATE TABLE IF NOT EXISTS "Exercises" (
                        "Id" TEXT NOT NULL CONSTRAINT "PK_Exercises" PRIMARY KEY,
                        "Title" TEXT NOT NULL,
                        "Difficulty" TEXT NOT NULL,
                        "Scenario" TEXT NOT NULL,
                        "Question" TEXT NOT NULL,
                        "OptionsJson" TEXT NOT NULL,
                        "CorrectAnswer" TEXT NOT NULL,
                        "Hint" TEXT NULL,
                        "Explanation" TEXT NOT NULL,
                        "ExerciseType" TEXT NOT NULL DEFAULT 'SingleChoice',
                        "ArtifactContent" TEXT NULL,
                        "TutorialId" INTEGER NULL REFERENCES "Tutorials" ("ID") ON DELETE SET NULL
                    );
                    """;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            var exerciseColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info('Exercises');";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    exerciseColumns.Add(reader.GetString(1));
            }

            if (!exerciseColumns.Contains("TutorialId"))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE \"Exercises\" ADD COLUMN \"TutorialId\" INTEGER NULL REFERENCES \"Tutorials\" (\"ID\") ON DELETE SET NULL;";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            if (!exerciseColumns.Contains("ExerciseType"))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE \"Exercises\" ADD COLUMN \"ExerciseType\" TEXT NOT NULL DEFAULT 'SingleChoice';";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            if (!exerciseColumns.Contains("ArtifactContent"))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE \"Exercises\" ADD COLUMN \"ArtifactContent\" TEXT NULL;";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE INDEX IF NOT EXISTS \"IX_Exercises_TutorialId\" ON \"Exercises\" (\"TutorialId\");";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        finally
        {
            if (openedHere)
                await database.Database.CloseConnectionAsync();
        }
    }
}