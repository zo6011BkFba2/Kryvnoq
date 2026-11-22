using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kryvnoq.Tests;

public sealed class ExerciseTutorialLinkTests
{
    [Fact]
    public async Task StarterTrainingCatalogLoadsFromTheExternalJsonFile()
    {
        var catalog = await TrainingCatalogSeedData.LoadAsync();

        var tutorials = catalog.Tutorials!;
        var exercises = catalog.Exercises!;
        var requiredSections = new[]
        {
            "### Purpose and scope", "### Evidence to collect", "### Investigation workflow",
            "### Common false positives and traps", "### Containment and escalation", "### Verification and closure"
        };
        Assert.True(tutorials.Count > 10);
        Assert.True(exercises.Count >= tutorials.Count);
        Assert.All(tutorials, tutorial =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tutorial.RelationalTags));
            Assert.All(requiredSections, heading => Assert.Contains(heading, tutorial.StepByStepInstructions, StringComparison.Ordinal));
            Assert.Contains("### Telemetry cues, pitfalls, and verification", tutorial.StepByStepInstructions, StringComparison.Ordinal);
            Assert.True(tutorial.StepByStepInstructions!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length >= 400);

            var telemetrySection = Kryvnoq.Desktop.Models.TutorialContentFormatter.Parse(tutorial.StepByStepInstructions)
                .Single(section => section.Heading == "Telemetry cues, pitfalls, and verification");
            Assert.NotEmpty(telemetrySection.Blocks);
            Assert.All(telemetrySection.Blocks, block => Assert.True(block.IsCallout));
            Assert.StartsWith("Telemetry:", telemetrySection.Blocks[0].Text, StringComparison.Ordinal);
        });
        Assert.All(Enumerable.Range(1, 10), category => Assert.Contains(tutorials, tutorial =>
            tutorial.RelationalTags!.Split(',', StringSplitOptions.TrimEntries).Contains($"A{category:00}", StringComparer.OrdinalIgnoreCase)));
        Assert.Contains(tutorials, tutorial => tutorial.RelationalTags!.Contains("SOC-01", StringComparison.Ordinal));
        Assert.Equal(exercises.Count, exercises.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(new[] { "SingleChoice", "MultiSelect", "OrderedSteps", "ArtifactAnalysis" }, type =>
            exercises.Any(exercise => exercise.ExerciseType == type));
        Assert.Contains(exercises, exercise => exercise.Difficulty == "Beginner");
        Assert.Contains(exercises, exercise => exercise.Difficulty == "Intermediate");
        Assert.Contains(exercises, exercise => exercise.Difficulty == "Advanced");
        Assert.All(exercises, exercise => Assert.All(exercise.Options!, option => Assert.False(string.IsNullOrWhiteSpace(option.Feedback))));
        Assert.Contains(exercises, exercise => exercise.Id == "SOC-06-MS-02" && exercise.ExerciseType == "MultiSelect");
        Assert.Contains(exercises, exercise => exercise.Id == "A03-2025-AA-02" && !string.IsNullOrWhiteSpace(exercise.ArtifactContent));
    }

    [Fact]
    public async Task MultiSelectOrderedAndArtifactExercisesValidateAndPersistTheirTypes()
    {
        using var database = new SqliteTestDatabase();
        var controller = new ExercisesController(database.Context);
        var requests = new[]
        {
            new ExercisesController.ExerciseContentRequest
            {
                Id = "MULTI", Title = "Triage signals", Difficulty = "Intermediate", Scenario = "Review signals.",
                Question = "Select all that apply.", Options = [new("Signal one", "Relevant."), new("Signal two", "Relevant."), new("Noise", "Not enough evidence.")],
                CorrectAnswer = "Signal one || Signal two", Explanation = "Use corroborating signals.", ExerciseType = "MultiSelect"
            },
            new ExercisesController.ExerciseContentRequest
            {
                Id = "ORDER", Title = "Response sequence", Difficulty = "Advanced", Scenario = "Respond safely.",
                Question = "Order steps.", Options = [new("Validate", "Confirm context."), new("Contain", "Limit impact.")],
                CorrectAnswer = "Validate || Contain", Explanation = "Validate before containment.", ExerciseType = "OrderedSteps"
            },
            new ExercisesController.ExerciseContentRequest
            {
                Id = "ARTIFACT", Title = "Read a log", Difficulty = "Beginner", Scenario = "Inspect the event.",
                Question = "What should be correlated?", Options = [new("Request ID", "Connects related records."), new("Color", "Not reliable evidence.")],
                CorrectAnswer = "Request ID", Explanation = "Correlate source records.", ExerciseType = "ArtifactAnalysis", ArtifactContent = "request_id=abc"
            }
        };

        foreach (var request in requests)
            Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedResult>(await controller.CreateExercise(request, CancellationToken.None));

        var saved = await database.Context.Exercises.OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(new[] { "ARTIFACT", "MULTI", "ORDER" }, saved.Select(item => item.Id));
        Assert.Equal("ArtifactAnalysis", saved[0].ExerciseType);
        Assert.Equal("request_id=abc", saved[0].ArtifactContent);
        Assert.Equal("MultiSelect", saved[1].ExerciseType);
        Assert.Equal("OrderedSteps", saved[2].ExerciseType);

        var missingArtifact = new ExercisesController.ExerciseContentRequest
        {
            Id = "NO-ARTIFACT", Title = "Missing artifact", Difficulty = "Beginner", Scenario = "Scenario.",
            Question = "Question?", Options = [new("A", "Feedback A"), new("B", "Feedback B")],
            CorrectAnswer = "A", Explanation = "Explanation.", ExerciseType = "ArtifactAnalysis"
        };
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(
            await controller.CreateExercise(missingArtifact, CancellationToken.None));
        Assert.Equal(3, await database.Context.Exercises.CountAsync());
    }

    [Fact]
    public async Task StarterExercisesLinkToTheirMatchingSeededOwaspTutorials()
    {
        using var database = new SqliteTestDatabase();
        await TutorialCatalogSeeder.SeedAsync(database.Context);
        await ExerciseCatalogSeeder.SeedAsync(database.Context);

        var tutorials = await database.Context.Tutorials.ToListAsync();
        var exercises = await database.Context.Exercises.Include(item => item.Tutorial).ToListAsync();

        var seed = await TrainingCatalogSeedData.LoadAsync();
        var expectedTutorialByExercise = seed.Exercises!.ToDictionary(item => item.Id!, item => item.TutorialTitle!, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(seed.Exercises.Count, exercises.Count);
        foreach (var exercise in exercises)
        {
            Assert.NotNull(exercise.TutorialId);
            Assert.Equal(expectedTutorialByExercise[exercise.Id], exercise.Tutorial!.Title);
            Assert.Contains(exercise.ExerciseType, TrainingCatalogSeedData.ExerciseTypes);
            Assert.All(System.Text.Json.JsonSerializer.Deserialize<List<ExerciseOption>>(
                exercise.OptionsJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!, option =>
                Assert.False(string.IsNullOrWhiteSpace(option.Feedback)));
        }
        Assert.Equal(seed.Tutorials!.Count, tutorials.Count);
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
    public async Task TutorialPutUpdatesAllGuideFields()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "Old title", Description = "Old", StepByStepInstructions = "Old steps", RelationalTags = "A01" };
        database.Context.Tutorials.Add(tutorial);
        await database.Context.SaveChangesAsync();

        var result = await new TutorialsController(database.Context).UpdateTutorial(tutorial.ID, new()
        {
            Title = "Updated guide",
            Description = "Updated summary",
            StepByStepInstructions = "1. Verify the control.",
            RelationalTags = "A05,Injection,CVE-2026-1234"
        }, CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(result);
        var saved = await database.Context.Tutorials.SingleAsync();
        Assert.Equal("Updated guide", saved.Title);
        Assert.Equal("Updated summary", saved.Description);
        Assert.Equal("1. Verify the control.", saved.StepByStepInstructions);
        Assert.Equal("A05,Injection,CVE-2026-1234", saved.RelationalTags);
    }

    [Fact]
    public async Task ExercisePutUpdatesPracticeAndResolvesTutorialTitle()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "Injection guide", RelationalTags = "A05" };
        database.Context.Tutorials.Add(tutorial);
        var exercise = CreateExercise("CUSTOM-05", tutorial);
        database.Context.Exercises.Add(exercise);
        await database.Context.SaveChangesAsync();

        var result = await new ExercisesController(database.Context).UpdateExercise(exercise.Id, new()
        {
            Title = "Safe query construction",
            Difficulty = "Advanced",
            Scenario = "A search endpoint accepts user input.",
            Question = "How should the query be built?",
            Options = [new("Use parameters", "Keeps data out of query syntax."), new("Concatenate raw input", "Allows input to alter syntax.")],
            CorrectAnswer = "Use parameters",
            Hint = "Treat input as data.",
            Explanation = "Parameters separate data and instructions.",
            TutorialTitle = tutorial.Title
        }, CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(result);
        var saved = await database.Context.Exercises.SingleAsync();
        Assert.Equal("Safe query construction", saved.Title);
        Assert.Equal("Advanced", saved.Difficulty);
        Assert.Equal("A search endpoint accepts user input.", saved.Scenario);
        Assert.Equal(tutorial.ID, saved.TutorialId);
        Assert.Equal("Use parameters", saved.CorrectAnswer);
    }

    [Fact]
    public async Task ExerciseCreateAndImportResolveTutorialIdsAndTitles()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "A05: Injection guide", RelationalTags = "A05" };
        database.Context.Tutorials.Add(tutorial);
        await database.Context.SaveChangesAsync();
        var controller = new ExercisesController(database.Context);
        var request = new ExercisesController.ExerciseContentRequest
        {
            Id = "POST-A05",
            Title = "Created exercise",
            Difficulty = "Beginner",
            Scenario = "Review input handling.",
            Question = "What is safe?",
            Options = [new("Parameterized", "Separates data."), new("Concatenated", "Mixes syntax.")],
            CorrectAnswer = "Parameterized",
            Explanation = "Use parameter binding.",
            TutorialId = tutorial.ID
        };

        var createResult = await controller.CreateExercise(request, CancellationToken.None);
        Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedResult>(createResult);
        Assert.Equal(tutorial.ID, (await database.Context.Exercises.SingleAsync()).TutorialId);

        const string importJson = """
            [{"id":"IMPORT-A05","title":"Imported exercise","difficulty":"Beginner","scenario":"Review a request.","question":"What is safe?","options":[{"text":"Bind parameters","feedback":"Separates data."},{"text":"Build a string","feedback":"Mixes data and syntax."}],"correctAnswer":"Bind parameters","explanation":"Parameters are safer.","tutorialTitle":"A05: Injection guide"}]
            """;
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(importJson));
        var file = new FormFile(stream, 0, stream.Length, "file", "exercises.json")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/json"
        };

        var importResult = await controller.ImportExercises(file, CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(importResult);
        Assert.Equal(tutorial.ID, (await database.Context.Exercises.SingleAsync(item => item.Id == "IMPORT-A05")).TutorialId);
    }

    [Fact]
    public async Task DeletingUnifiedTrainingModuleRemovesGuideAndAllLinkedExercises()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "A05: Injection guide", RelationalTags = "A05" };
        database.Context.Tutorials.Add(tutorial);
        await database.Context.SaveChangesAsync();
        database.Context.Exercises.AddRange(CreateExercise("A05-1", tutorial), CreateExercise("A05-2", tutorial));
        database.Context.Exercises.Add(CreateExercise("STANDALONE", null!));
        await database.Context.SaveChangesAsync();

        var result = await new TutorialsController(database.Context).DeleteTrainingModule(tutorial.ID, CancellationToken.None);

        Assert.IsType<Microsoft.AspNetCore.Mvc.NoContentResult>(result);
        Assert.Empty(await database.Context.Tutorials.ToListAsync());
        Assert.Equal("STANDALONE", (await database.Context.Exercises.SingleAsync()).Id);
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
                INSERT INTO "Exercises" ("Id", "Title", "Difficulty", "Scenario", "Question", "OptionsJson", "CorrectAnswer", "Explanation")
                VALUES ('legacy-exercise', 'Legacy', 'Beginner', 'Scenario', 'Question', '[]', 'Safe', 'Explanation');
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
        Assert.Contains("ExerciseType", exerciseColumns);
        Assert.Contains("ArtifactContent", exerciseColumns);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT \"ExerciseType\", \"ArtifactContent\" FROM \"Exercises\" WHERE \"Id\" = 'legacy-exercise';";
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("SingleChoice", reader.GetString(0));
            Assert.True(reader.IsDBNull(1));
        }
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

    private static Exercise CreateExercise(string id, Tutorial? tutorial) => new()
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
