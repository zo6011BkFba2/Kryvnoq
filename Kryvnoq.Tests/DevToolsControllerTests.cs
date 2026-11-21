using System.Reflection;
using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Kryvnoq.Tests;

public sealed class DevToolsControllerTests
{
    [Fact]
    public async Task ResetTrainingReplacesOnlyTheTrainingCatalogAndRestoresLinkedDefaults()
    {
        using var database = new SqliteTestDatabase();
        await TutorialCatalogSeeder.SeedAsync(database.Context);
        await ExerciseCatalogSeeder.SeedAsync(database.Context);
        database.Context.Vulnerabilities.Add(CreateFinding());
        await database.Context.SaveChangesAsync();
        var controller = CreateController(database.Context, "Development");

        var result = await controller.ResetTrainingCatalog(CancellationToken.None);
        var catalog = await TrainingCatalogSeedData.LoadAsync();

        Assert.True(result is OkObjectResult, System.Text.Json.JsonSerializer.Serialize((result as ObjectResult)?.Value));
        var tutorials = await database.Context.Tutorials.OrderBy(item => item.ID).ToListAsync();
        Assert.Equal(catalog.Tutorials!.Count, tutorials.Count);
        Assert.Equal(Enumerable.Range(1, catalog.Tutorials.Count), tutorials.Select(item => item.ID));
        var exercises = await database.Context.Exercises.Include(item => item.Tutorial).ToListAsync();
        Assert.Equal(catalog.Exercises!.Count, exercises.Count);
        Assert.All(exercises, exercise => Assert.NotNull(exercise.TutorialId));
        Assert.All(exercises, exercise => Assert.Equal(
            catalog.Exercises.Single(seed => seed.Id == exercise.Id).TutorialTitle,
            exercise.Tutorial!.Title));
        Assert.Equal(1, await database.Context.Vulnerabilities.CountAsync());
    }

    [Fact]
    public async Task SampleScanSeedIsMappedAcrossFirstFiveCategoriesAndIdempotent()
    {
        using var database = new SqliteTestDatabase();
        var controller = CreateController(database.Context, "Development");

        var first = await controller.SeedSampleScan(CancellationToken.None);
        var firstResponse = Assert.IsType<OkObjectResult>(first);
        var firstImported = firstResponse.Value!.GetType().GetProperty("Imported")!.GetValue(firstResponse.Value);
        Assert.Equal(5, firstImported);
        Assert.Equal(5, await database.Context.Vulnerabilities.CountAsync());
        var second = await controller.SeedSampleScan(CancellationToken.None);
        var findings = await database.Context.Vulnerabilities.OrderBy(item => item.PluginId).ToListAsync();

        Assert.IsType<OkObjectResult>(first);
        Assert.IsType<OkObjectResult>(second);
        Assert.Equal(5, findings.Count);
        Assert.Contains(findings, finding => finding.PluginName!.StartsWith("A01", StringComparison.Ordinal));
        Assert.Contains(findings, finding => finding.PluginName!.StartsWith("A02", StringComparison.Ordinal));
        Assert.Contains(findings, finding => finding.PluginName!.StartsWith("A03", StringComparison.Ordinal));
        Assert.Contains(findings, finding => finding.PluginName!.StartsWith("A04", StringComparison.Ordinal));
        Assert.Contains(findings, finding => finding.PluginName!.StartsWith("A05", StringComparison.Ordinal));
        Assert.All(findings, finding => Assert.Contains("DEMO DATA", finding.Description, StringComparison.Ordinal));
        Assert.All(findings, finding => Assert.False(string.IsNullOrWhiteSpace(finding.Evidence)));
        Assert.All(findings, finding => Assert.False(string.IsNullOrWhiteSpace(finding.Remediation)));
    }

    [Fact]
    public async Task DeveloperEndpointsRejectNonDevelopmentEnvironment()
    {
        using var database = new SqliteTestDatabase();
        var controller = CreateController(database.Context, "Production");

        var reset = await controller.ResetTrainingCatalog(CancellationToken.None);
        var seed = await controller.SeedSampleScan(CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(reset);
        Assert.IsType<BadRequestObjectResult>(seed);
        Assert.Empty(await database.Context.Tutorials.ToListAsync());
        Assert.Equal(0, await database.Context.Tutorials.CountAsync());
        var resetTutorials = await database.Context.Tutorials.ToListAsync();
        Assert.Empty(resetTutorials);
        Assert.Empty(await database.Context.Exercises.ToListAsync());
        Assert.Empty(await database.Context.Vulnerabilities.ToListAsync());
    }

    [Fact]
    public void CountsIncludeExerciseCountAndEnvironment()
    {
        using var database = new SqliteTestDatabase();
        var result = CreateController(database.Context, "Development").GetCounts();
        var ok = Assert.IsType<OkObjectResult>(result);
        var exerciseCount = ok.Value!.GetType().GetProperty("ExerciseCount", BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(exerciseCount);
        Assert.Equal(0, exerciseCount!.GetValue(ok.Value));
        Assert.Equal(true, ok.Value.GetType().GetProperty("IsDevelopment")!.GetValue(ok.Value));
    }

    private static DevToolsController CreateController(KryvnoqAPI.Data.AppDbContext database, string environmentName) =>
        new(database, NullLogger<DevToolsController>.Instance, new TestWebHostEnvironment(environmentName));

    private static Vulnerability CreateFinding()
    {
        var finding = new Vulnerability { Host = "keep.example.test", PluginId = "KEEP", CVE = "CVE-2099-1" };
        finding.DeduplicationKey = Vulnerability.CreateDeduplicationKey(finding.Host, finding.PluginId, finding.CVE);
        return finding;
    }

    private sealed class TestWebHostEnvironment(string environmentName) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Kryvnoq.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = environmentName;
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
