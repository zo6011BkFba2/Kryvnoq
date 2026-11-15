using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Models;

namespace Kryvnoq.Tests;

public sealed class TutorialsControllerTests
{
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
}
