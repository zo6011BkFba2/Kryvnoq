using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kryvnoq.Tests;

public sealed class ExerciseTutorialLinkTests
{
    [Fact]
    public async Task StarterExercisesLinkToTheirMatchingSeededOwaspTutorials()
    {
        using var database = new SqliteTestDatabase();
        await TutorialCatalogSeeder.SeedAsync(database.Context);
        await ExerciseCatalogSeeder.SeedAsync(database.Context);

        var tutorials = await database.Context.Tutorials.ToListAsync();
        var exercises = await database.Context.Exercises.Include(item => item.Tutorial).ToListAsync();

        Assert.Equal(10, exercises.Count);
        foreach (var exercise in exercises)
        {
            Assert.NotNull(exercise.TutorialId);
            Assert.Contains(exercise.Id, exercise.Tutorial!.RelationalTags!, StringComparison.Ordinal);
            Assert.StartsWith(exercise.Id, exercise.Tutorial.Title!, StringComparison.Ordinal);
        }
        Assert.Equal(10, tutorials.Count);
    }

    [Fact]
    public async Task ExerciseAndTutorialMatchResponsesExposeTheirLinkedContent()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "A05: Injection guide", RelationalTags = "A05,Injection" };
        database.Context.Tutorials.Add(tutorial);
        await database.Context.SaveChangesAsync();
        var exercise = CreateExercise("A05", tutorial);
        database.Context.Exercises.Add(exercise);
        await database.Context.SaveChangesAsync();

        var exercisesAction = await new ExercisesController(database.Context).GetExercises();
        var exercises = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(exercisesAction.Result)
            .Value as IReadOnlyList<ExercisesController.ExerciseDto>;
        var tutorialAction = await new TutorialsController(database.Context).GetTutorials(tag: "A05");
        var tutorialResult = Assert.IsType<TutorialsController.TutorialSearchResult>(
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(tutorialAction.Result).Value);
        var tutorialMatch = Assert.Single(tutorialResult.Tutorials);

        var exerciseDto = Assert.Single(exercises!);
        Assert.Equal(tutorial.ID, exerciseDto.TutorialId);
        Assert.Equal(tutorial.Title, exerciseDto.RelatedTutorialTitle);
        Assert.Equal(exercise.Id, Assert.Single(tutorialMatch.LinkedExercises).Id);
    }

    [Fact]
    public async Task DeletingATutorialKeepsItsExerciseAndClearsTheLink()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "A05: Injection guide", RelationalTags = "A05,Injection" };
        var exercise = CreateExercise("A05", tutorial);
        database.Context.AddRange(tutorial, exercise);
        await database.Context.SaveChangesAsync();
        var controller = new TutorialsController(database.Context);

        var result = await controller.DeleteTutorial(tutorial.ID, CancellationToken.None);
        var retainedExercise = await database.Context.Exercises.SingleAsync();

        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(result);
        Assert.Null(retainedExercise.TutorialId);
        Assert.Equal(DeleteBehavior.SetNull, database.Context.Model.FindEntityType(typeof(Exercise))!
            .GetForeignKeys().Single(foreignKey => foreignKey.Properties.Any(property => property.Name == nameof(KryvnoqAPI.Models.Exercise.TutorialId)))
            .DeleteBehavior);
    }

    [Fact]
    public async Task StartupSchemaInitializerAddsNullableTutorialForeignKeyToExistingExerciseTable()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE "Tutorials" ("ID" INTEGER NOT NULL PRIMARY KEY, "Title" TEXT NULL);
                CREATE TABLE "Vulnerabilities" ("ID" INTEGER NOT NULL PRIMARY KEY, "DeduplicationKey" TEXT NOT NULL DEFAULT '');
                CREATE TABLE "Exercises" (
                    "Id" TEXT NOT NULL PRIMARY KEY, "Title" TEXT NOT NULL, "Difficulty" TEXT NOT NULL,
                    "Scenario" TEXT NOT NULL, "Question" TEXT NOT NULL, "OptionsJson" TEXT NOT NULL,
                    "CorrectAnswer" TEXT NOT NULL, "Hint" TEXT NULL, "Explanation" TEXT NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        await using var database = new AppDbContext(options);
        await DatabaseSchemaInitializer.EnsureCurrentAsync(database);
        await DatabaseSchemaInitializer.EnsureCurrentAsync(database);

        var exerciseColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info('Exercises');";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                exerciseColumns.Add(reader.GetString(1));
        }

        var foreignKey = await ReadExerciseTutorialForeignKeyAsync(connection);
        Assert.Contains("TutorialId", exerciseColumns);
        Assert.Equal("Tutorials", foreignKey.Table);
        Assert.Equal("ID", foreignKey.PrincipalColumn);
        Assert.Equal("SET NULL", foreignKey.OnDelete);
    }

    private static async Task<(string Table, string PrincipalColumn, string OnDelete)> ReadExerciseTutorialForeignKeyAsync(
        SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_key_list('Exercises');";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (reader.GetString(3) == "TutorialId")
                return (reader.GetString(2), reader.GetString(4), reader.GetString(6));
        }

        throw new InvalidOperationException("The exercise-to-tutorial foreign key was not added.");
    }

    private static Exercise CreateExercise(string id, Tutorial tutorial) => new()
    {
        Id = id,
        Title = "A05 practice",
        Difficulty = "Beginner",
        Scenario = "A test scenario.",
        Question = "What is safe?",
        OptionsJson = "[]",
        CorrectAnswer = "Safe",
        Explanation = "Test explanation.",
        Tutorial = tutorial
    };
}
