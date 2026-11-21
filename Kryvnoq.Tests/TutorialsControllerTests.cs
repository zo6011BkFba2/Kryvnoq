using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kryvnoq.Tests;

public sealed class TutorialsControllerTests
{
    [Fact]
    public async Task GenerateModulePersistsGuideAndLinkedTypedExercises()
    {
        using var database = new SqliteTestDatabase();
        var finding = new Vulnerability
        {
            PluginName = "Example service finding",
            CVE = "CVE-2025-1234",
            Severity = "High",
            Description = "Training description",
            Evidence = "Training evidence",
            Remediation = "Vendor fix"
        };
        finding.DeduplicationKey = Vulnerability.CreateDeduplicationKey("host", "P-1", finding.CVE);
        database.Context.Vulnerabilities.Add(finding);
        await database.Context.SaveChangesAsync();
        var tutor = new StubTutorService();
        var controller = new TutorialsController(database.Context, tutor);

        var result = await controller.GenerateTrainingModule(new()
        {
            Topic = "CVE-2025-1234 investigation",
            VulnerabilityId = finding.ID,
            Difficulty = "Advanced"
        }, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(nameof(TutorialsController.GetTutorial), created.ActionName);
        Assert.Equal("CVE-2025-1234 investigation", tutor.Topic);
        Assert.Equal("Advanced", tutor.Difficulty);
        Assert.Equal(finding.ID, tutor.Vulnerability?.ID);
        var tutorial = await database.Context.Tutorials.SingleAsync();
        var exercises = await database.Context.Exercises.OrderBy(item => item.Id).ToListAsync();
        Assert.Equal("AI generated investigation guide", tutorial.Title);
        Assert.Equal(2, exercises.Count);
        Assert.All(exercises, exercise => Assert.Equal(tutorial.ID, exercise.TutorialId));
        Assert.Contains(exercises, exercise => exercise.ExerciseType == "ArtifactAnalysis" && exercise.ArtifactContent == "event=training");
        Assert.Contains(exercises, exercise => exercise.ExerciseType == "MultiSelect");
    }

    [Fact]
    public async Task GetTutorialsLabelsAnExactCveMatch()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Tutorials.Add(new Tutorial
        {
            Title = "CVE-specific lesson",
            RelationalTags = "CVE-2024-1111,A05"
        });
        await database.Context.SaveChangesAsync();
        var controller = new TutorialsController(database.Context);

        var result = await controller.GetTutorials(cve: "CVE-2024-1111");
        var tutorial = Assert.Single(ReadResult(result).Tutorials);

        Assert.Equal("Direct CVE Match", tutorial.MatchType);
        Assert.Contains("CVE-2024-1111", tutorial.MatchReason);
    }

    [Fact]
    public async Task GetTutorialsUsesAnExplicitCategoryMatchWhenNoCveMatchExists()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Tutorials.Add(new Tutorial
        {
            Title = "Injection lesson",
            RelationalTags = "A05,Injection"
        });
        await database.Context.SaveChangesAsync();
        var controller = new TutorialsController(database.Context);

        var result = await controller.GetTutorials(tag: "A05", cve: "CVE-2024-9999");
        var tutorial = Assert.Single(ReadResult(result).Tutorials);

        Assert.Equal("Category Match", tutorial.MatchType);
        Assert.Contains("No direct CVE tutorial found", ReadResult(result).MatchNotice);
    }

    [Fact]
    public async Task GetTutorialsDisclosesWhenItFallsBackToGeneralOwaspReferences()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Tutorials.Add(new Tutorial
        {
            Title = "General secure design",
            RelationalTags = "A06"
        });
        await database.Context.SaveChangesAsync();
        var controller = new TutorialsController(database.Context);

        var result = await controller.GetTutorials(cve: "CVE-2024-9999");
        var response = ReadResult(result);

        Assert.Equal("General OWASP Reference", Assert.Single(response.Tutorials).MatchType);
        Assert.Equal("No direct CVE tutorial found — showing general OWASP guidance.", response.MatchNotice);
    }

    private static TutorialsController.TutorialSearchResult ReadResult(
        Microsoft.AspNetCore.Mvc.ActionResult<TutorialsController.TutorialSearchResult> action)
    {
        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(action.Result);
        return Assert.IsType<TutorialsController.TutorialSearchResult>(ok.Value);
    }

    private sealed class StubTutorService : IOllamaTutorService
    {
        public string? Topic { get; private set; }
        public string? Difficulty { get; private set; }
        public Vulnerability? Vulnerability { get; private set; }

        public async IAsyncEnumerable<string> StreamResponseAsync(
            string message,
            IReadOnlyList<ChatTurn> history,
            Vulnerability? vulnerability,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task<TrainingCatalogSeedData> GenerateTrainingModuleAsync(
            string topic,
            Vulnerability? vulnerability,
            IReadOnlyList<string> existingTitles,
            string? difficulty = null,
            CancellationToken cancellationToken = default)
        {
            Topic = topic;
            Difficulty = difficulty;
            Vulnerability = vulnerability;
            return Task.FromResult(new TrainingCatalogSeedData
            {
                Tutorials = [new TutorialSeedData
                {
                    Title = "AI generated investigation guide",
                    Description = "Practice evidence-led triage.",
                    StepByStepInstructions = "1. Validate. 2. Correlate.",
                    RelationalTags = "SOC-GENERATED"
                }],
                Exercises =
                [
                    new ExerciseSeedData
                    {
                        Id = "AI-MULTI", Title = "Select evidence", Difficulty = "Advanced", Scenario = "Review evidence.",
                        Question = "Select both.", ExerciseType = "MultiSelect",
                        Options = [new("Event ID", "Correlates records."), new("Owner", "Establishes scope."), new("Guess", "Not evidence.")],
                        CorrectAnswer = "Event ID || Owner", Explanation = "Use multiple reliable sources."
                    },
                    new ExerciseSeedData
                    {
                        Id = "AI-ARTIFACT", Title = "Analyze event", Difficulty = "Advanced", Scenario = "Inspect event.",
                        Question = "What is next?", ExerciseType = "ArtifactAnalysis", ArtifactContent = "event=training",
                        Options = [new("Correlate request ID", "Connects records."), new("Close immediately", "Skips validation.")],
                        CorrectAnswer = "Correlate request ID", Explanation = "Correlate with authoritative logs."
                    }
                ]
            });
        }
    }
}
