using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class TutorialsController : ControllerBase
{
    private readonly AppDbContext _db;

    public TutorialsController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<TutorialSearchResult>> GetTutorials(
        [FromQuery] string? search = null,
        [FromQuery] string? tag = null,
        [FromQuery] string? cve = null,
        [FromQuery] string? severity = null)
    {
        var tutorials = await _db.Tutorials.AsNoTracking().OrderBy(t => t.Title).ToListAsync();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            tutorials = tutorials.Where(t =>
                (t.Title?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (t.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (t.StepByStepInstructions?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (t.RelationalTags?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            var requestedTag = tag.Trim();
            tutorials = tutorials.Where(t => GetTags(t).Any(tutorialTag =>
                string.Equals(tutorialTag, requestedTag, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        var cveTerms = SplitTerms(cve)
            .Where(term => term.StartsWith("CVE-", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var directMatches = cveTerms.Length == 0
            ? []
            : tutorials.Where(tutorial => GetTags(tutorial).Any(tutorialTag =>
                cveTerms.Contains(tutorialTag, StringComparer.OrdinalIgnoreCase))).ToList();

        var categoryTerms = new[] { tag, severity }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var categoryMatches = categoryTerms.Length == 0
            ? []
            : tutorials.Where(tutorial => GetTags(tutorial).Any(tutorialTag =>
                categoryTerms.Contains(tutorialTag, StringComparer.OrdinalIgnoreCase))).ToList();

        if (directMatches.Count > 0)
        {
            var matches = directMatches
                .Concat(categoryMatches)
                .DistinctBy(tutorial => tutorial.ID)
                .Select(tutorial => new TutorialMatch(
                    tutorial.ID,
                    tutorial.Title,
                    tutorial.Description,
                    tutorial.StepByStepInstructions,
                    tutorial.RelationalTags,
                    directMatches.Any(match => match.ID == tutorial.ID) ? "Direct CVE Match" : "Category Match",
                    directMatches.Any(match => match.ID == tutorial.ID)
                        ? $"The tutorial is tagged with {string.Join(", ", cveTerms.Where(term => GetTags(tutorial).Contains(term, StringComparer.OrdinalIgnoreCase)))}."
                        : $"The tutorial matches the selected category: {string.Join(", ", categoryTerms.Where(term => GetTags(tutorial).Contains(term, StringComparer.OrdinalIgnoreCase)))}."))
                .ToList();
            return Ok(new TutorialSearchResult(matches, null));
        }

        if (categoryMatches.Count > 0)
        {
            var matches = categoryMatches.Select(tutorial => new TutorialMatch(
                tutorial.ID,
                tutorial.Title,
                tutorial.Description,
                tutorial.StepByStepInstructions,
                tutorial.RelationalTags,
                "Category Match",
                $"The tutorial is tagged with {string.Join(", ", categoryTerms.Where(term => GetTags(tutorial).Contains(term, StringComparer.OrdinalIgnoreCase)))}."))
                .ToList();
            var notice = cveTerms.Length > 0
                ? "No direct CVE tutorial found — showing category matches."
                : "Showing tutorials tagged to the selected category.";
            return Ok(new TutorialSearchResult(matches, notice));
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            return Ok(new TutorialSearchResult(
                [],
                "No tutorials match the selected category. Clear the tag filter to browse general OWASP guidance."));
        }

        var generalMatches = tutorials.Select(tutorial => new TutorialMatch(
            tutorial.ID,
            tutorial.Title,
            tutorial.Description,
            tutorial.StepByStepInstructions,
            tutorial.RelationalTags,
            "General OWASP Reference",
            "Included as general OWASP learning material; it is not a direct CVE or category match."))
            .ToList();
        var generalNotice = cveTerms.Length > 0
            ? "No direct CVE tutorial found — showing general OWASP guidance."
            : "Showing general OWASP references.";
        return Ok(new TutorialSearchResult(generalMatches, generalNotice));
    }

    private static string[] SplitTerms(string? value) => (value ?? string.Empty)
        .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IEnumerable<string> GetTags(Tutorial tutorial) =>
        (tutorial.RelationalTags ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public sealed record TutorialSearchResult(IReadOnlyList<TutorialMatch> Tutorials, string? MatchNotice);

    public sealed record TutorialMatch(
        int Id,
        string? Title,
        string? Description,
        string? StepByStepInstructions,
        string? RelationalTags,
        string MatchType,
        string MatchReason);
}
