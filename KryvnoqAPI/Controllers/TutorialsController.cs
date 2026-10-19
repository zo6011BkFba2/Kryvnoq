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
    public async Task<ActionResult<IReadOnlyList<Tutorial>>> GetTutorials(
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

        if (!string.IsNullOrWhiteSpace(cve))
        {
            var cveTerm = cve.Trim();
            var cveMatches = tutorials.Where(tutorial => GetTags(tutorial).Any(tutorialTag =>
                tutorialTag.Contains(cveTerm, StringComparison.OrdinalIgnoreCase))).ToList();
            if (cveMatches.Count > 0)
                tutorials = cveMatches;
        }

        if (!string.IsNullOrWhiteSpace(severity) &&
            (string.IsNullOrWhiteSpace(cve) || !tutorials.Any(tutorial => GetTags(tutorial).Any(tutorialTag =>
                tutorialTag.Contains(cve.Trim(), StringComparison.OrdinalIgnoreCase)))))
        {
            var severityTerm = severity.Trim();
            var severityMatches = tutorials.Where(tutorial => GetTags(tutorial).Any(tutorialTag =>
                string.Equals(tutorialTag, severityTerm, StringComparison.OrdinalIgnoreCase))).ToList();
            if (severityMatches.Count > 0)
                tutorials = severityMatches;
        }

        return Ok(tutorials);
    }

    private static IEnumerable<string> GetTags(Tutorial tutorial) =>
        (tutorial.RelationalTags ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
