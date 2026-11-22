using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.Json;

namespace KryvnoqAPI.Controllers;

// Keeps matching and authoring in one API so the frontend receives the same tags and rationale for every tutorial source.
[ApiController]
[Route("api/[controller]")]
public sealed class TutorialsController : ControllerBase
{
    private const long MaximumImportBytes = 5 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly IOllamaTutorService? _tutor;

    public TutorialsController(AppDbContext db, IOllamaTutorService? tutor = null)
    {
        _db = db;
        _tutor = tutor;
    }

    [HttpPost("generate-module")]
    public async Task<IActionResult> GenerateTrainingModule(
        [FromBody] GenerateModuleRequest request,
        CancellationToken cancellationToken)
    {
        if (_tutor is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AI module generation is unavailable." });
        if (string.IsNullOrWhiteSpace(request.Topic) || request.Topic.Trim().Length > 500)
            return BadRequest(new { error = "Topic is required and must be 500 characters or fewer." });
        if (!string.IsNullOrWhiteSpace(request.Difficulty) &&
            !new[] { "Beginner", "Intermediate", "Advanced" }.Contains(request.Difficulty.Trim(), StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "Difficulty must be Beginner, Intermediate, or Advanced." });

        Vulnerability? vulnerability = null;
        if (request.VulnerabilityId is int vulnerabilityId)
        {
            if (vulnerabilityId <= 0)
                return BadRequest(new { error = "VulnerabilityId must be a positive integer." });
            vulnerability = await _db.Vulnerabilities.AsNoTracking()
                .FirstOrDefaultAsync(item => item.ID == vulnerabilityId, cancellationToken);
            if (vulnerability is null)
                return NotFound(new { error = "The selected vulnerability was not found." });
        }

        try
        {
            var existingTitles = await _db.Tutorials.AsNoTracking()
                .Where(tutorial => tutorial.Title != null)
                .Select(tutorial => tutorial.Title!)
                .ToListAsync(cancellationToken);
            TrainingCatalogSeedData catalog = await _tutor.GenerateTrainingModuleAsync(
                request.Topic.Trim(),
                vulnerability,
                existingTitles,
                request.Difficulty,
                cancellationToken);

            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
            var seedTutorial = catalog.Tutorials!.Single();
            var tutorial = new Tutorial
            {
                Title = seedTutorial.Title,
                Description = seedTutorial.Description,
                StepByStepInstructions = seedTutorial.StepByStepInstructions,
                RelationalTags = seedTutorial.RelationalTags
            };
            _db.Tutorials.Add(tutorial);
            await _db.SaveChangesAsync(cancellationToken);

            var exercises = catalog.Exercises!.Select(exercise => new Exercise
            {
                Id = exercise.Id!,
                Title = exercise.Title!,
                Difficulty = exercise.Difficulty!,
                Scenario = exercise.Scenario!,
                Question = exercise.Question!,
                OptionsJson = TrainingCatalogSeedData.SerializeOptions(exercise.Options!),
                CorrectAnswer = exercise.CorrectAnswer!,
                Hint = exercise.Hint,
                Explanation = exercise.Explanation!,
                ExerciseType = exercise.ExerciseType ?? "SingleChoice",
                ArtifactContent = exercise.ArtifactContent,
                TutorialId = tutorial.ID
            }).ToList();
            _db.Exercises.AddRange(exercises);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CreatedAtAction(nameof(GetTutorial), new { id = tutorial.ID }, new
            {
                tutorialId = tutorial.ID,
                tutorial,
                exercises
            });
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    // Validate at the server boundary as well as in the UI because bulk imports and other clients bypass the form.
    [HttpPost]
    public async Task<IActionResult> CreateTutorial(
        [FromBody] TutorialContentRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateTutorial(request);
        if (validationError is not null)
            return BadRequest(new { error = validationError });

        var tutorial = ToTutorial(request);
        _db.Tutorials.Add(tutorial);
        await _db.SaveChangesAsync(cancellationToken);
        return Created($"/api/tutorials/{tutorial.ID}", tutorial);
    }

    public sealed class GenerateModuleRequest
    {
        public string? Topic { get; set; }
        public int? VulnerabilityId { get; set; }
        public string? Difficulty { get; set; }
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateTutorial(
        int id,
        [FromBody] TutorialContentRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateTutorial(request);
        if (validationError is not null)
            return BadRequest(new { error = validationError });

        var tutorial = await _db.Tutorials.FirstOrDefaultAsync(item => item.ID == id, cancellationToken);
        if (tutorial is null)
            return NotFound(new { error = "Tutorial not found." });

        var updated = ToTutorial(request);
        tutorial.Title = updated.Title;
        tutorial.Description = updated.Description;
        tutorial.StepByStepInstructions = updated.StepByStepInstructions;
        tutorial.RelationalTags = updated.RelationalTags;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(tutorial);
    }

    // Keep an in-app template endpoint so instructors can start from the exact schema accepted by this API.
    [HttpGet("import-template")]
    public IActionResult GetImportTemplate()
    {
        const string template = """
            [
              {
                "title": "A05: Example tutorial",
                "description": "A short learning objective.",
                "stepByStepInstructions": "1. Review the scenario.\n2. Record a safe remediation step.",
                "relationalTags": "A05,Injection"
              }
            ]
            """;
        return File(Encoding.UTF8.GetBytes(template), "application/json", "kryvnoq-tutorial-import-template.json");
    }

    // Bound file size and row count before persistence so malformed or oversized training packs cannot partially load.
    [HttpPost("import")]
    [RequestSizeLimit(MaximumImportBytes)]
    public async Task<IActionResult> ImportTutorials([FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "Choose a non-empty .json or .csv tutorial file." });
        if (file.Length > MaximumImportBytes)
            return BadRequest(new { error = "Tutorial imports must be 5 MB or smaller." });

        var extension = Path.GetExtension(file.FileName);
        if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "Tutorial imports must use a .json or .csv file." });

        List<TutorialContentRequest> tutorials;
        try
        {
            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, true);
            var content = await reader.ReadToEndAsync(cancellationToken);
            tutorials = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                ? JsonSerializer.Deserialize<List<TutorialContentRequest>>(content, JsonOptions) ?? []
                : ParseCsv(content);
        }
        catch (JsonException ex)
        {
            return BadRequest(new { error = $"Tutorial JSON is invalid: {ex.Message}" });
        }
        catch (FormatException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (tutorials.Count is 0 or > 500)
            return BadRequest(new { error = "The file must contain between 1 and 500 tutorials." });

        for (var index = 0; index < tutorials.Count; index++)
        {
            var error = ValidateTutorial(tutorials[index]);
            if (error is not null)
                return BadRequest(new { error = $"Tutorial row {index + 1}: {error}" });
        }

        // Parsing and validating all rows first makes the transaction short and guarantees all-or-nothing imports.
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        _db.Tutorials.AddRange(tutorials.Select(ToTutorial));
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { imported = tutorials.Count });
    }

    // Seeder behavior is seed-on-empty, so deletion is a durable content-management choice.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteTutorial(int id, CancellationToken cancellationToken)
    {
        var tutorial = await _db.Tutorials.FirstOrDefaultAsync(item => item.ID == id, cancellationToken);
        if (tutorial is null)
            return NotFound(new { error = "Tutorial not found." });

        _db.Tutorials.Remove(tutorial);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpDelete("modules")]
    public async Task<IActionResult> DeleteAllTrainingModules(CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var deletedExercises = await _db.Exercises.ExecuteDeleteAsync(cancellationToken);
        var deletedTutorials = await _db.Tutorials.ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { DeletedExercises = deletedExercises, DeletedTutorials = deletedTutorials });
    }

    // A module is one guide and all its linked practice items; remove them in one transaction.
    [HttpDelete("{id:int}/module")]
    public async Task<IActionResult> DeleteTrainingModule(int id, CancellationToken cancellationToken)
    {
        var tutorial = await _db.Tutorials.FirstOrDefaultAsync(item => item.ID == id, cancellationToken);
        if (tutorial is null)
            return NotFound(new { error = "Training module not found." });

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var exercises = await _db.Exercises
            .Where(item => item.TutorialId == id)
            .ToListAsync(cancellationToken);
        _db.Exercises.RemoveRange(exercises);
        _db.Tutorials.Remove(tutorial);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    // Match specificity is part of the response contract; clients should not imply general guidance is a direct CVE fix.
    [HttpGet]
    public async Task<ActionResult<TutorialSearchResult>> GetTutorials(
        [FromQuery] string? search = null,
        [FromQuery] string? tag = null,
        [FromQuery] string? cve = null,
        [FromQuery] string? severity = null)
    {
        var tutorials = await _db.Tutorials.AsNoTracking().OrderBy(t => t.Title).ToListAsync();
        var linkedExercises = await _db.Exercises.AsNoTracking()
            .Where(exercise => exercise.TutorialId != null)
            .OrderBy(exercise => exercise.Title)
            .Select(exercise => new
            {
                exercise.TutorialId,
                LinkedExercise = new LinkedExercise(exercise.Id, exercise.Title, exercise.Difficulty)
            })
            .ToListAsync();
        var exercisesByTutorial = linkedExercises
            .GroupBy(item => item.TutorialId!.Value)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<LinkedExercise>)group.Select(item => item.LinkedExercise).ToList());

        TutorialMatch CreateMatch(Tutorial tutorial, string matchType, string matchReason) => new(
            tutorial.ID,
            tutorial.Title,
            tutorial.Description,
            tutorial.StepByStepInstructions,
            tutorial.RelationalTags,
            matchType,
            matchReason,
            exercisesByTutorial.GetValueOrDefault(tutorial.ID, []));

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

        // Prefer exact CVE-tagged learning material, then include category context without implying it is an exact match.
        if (directMatches.Count > 0)
        {
            var matches = directMatches
                .Concat(categoryMatches)
                .DistinctBy(tutorial => tutorial.ID)
                .Select(tutorial => CreateMatch(
                    tutorial,
                    directMatches.Any(match => match.ID == tutorial.ID) ? "Direct CVE Match" : "Category Match",
                    directMatches.Any(match => match.ID == tutorial.ID)
                        ? $"The tutorial is tagged with {string.Join(", ", cveTerms.Where(term => GetTags(tutorial).Contains(term, StringComparer.OrdinalIgnoreCase)))}."
                        : $"The tutorial matches the selected category: {string.Join(", ", categoryTerms.Where(term => GetTags(tutorial).Contains(term, StringComparer.OrdinalIgnoreCase)))}."))
                .ToList();
            return Ok(new TutorialSearchResult(matches, null));
        }

        if (categoryMatches.Count > 0)
        {
            var matches = categoryMatches.Select(tutorial => CreateMatch(
                tutorial,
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
            // An explicit category with no matching content stays empty instead of implying general content is relevant.
            return Ok(new TutorialSearchResult(
                [],
                "No tutorials match the selected category. Clear the tag filter to browse general OWASP guidance."));
        }

        // Label general references explicitly so a missing direct or category match is never silent.
        var generalMatches = tutorials.Select(tutorial => CreateMatch(
            tutorial,
            "General OWASP Reference",
            "Included as general OWASP learning material; it is not a direct CVE or category match."))
            .ToList();
        var generalNotice = cveTerms.Length > 0
            ? "No direct CVE tutorial found — showing general OWASP guidance."
            : "Showing general OWASP references.";
        return Ok(new TutorialSearchResult(generalMatches, generalNotice));
    }

    // Retained for clients that need to reopen one item without re-running the full match query.
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Tutorial>> GetTutorial(int id, CancellationToken cancellationToken)
    {
        var tutorial = await _db.Tutorials.AsNoTracking()
            .FirstOrDefaultAsync(item => item.ID == id, cancellationToken);
        return tutorial is null ? NotFound(new { error = "Tutorial not found." }) : Ok(tutorial);
    }

    private static string[] SplitTerms(string? value) => (value ?? string.Empty)
        .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IEnumerable<string> GetTags(Tutorial tutorial) =>
        (tutorial.RelationalTags ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static Tutorial ToTutorial(TutorialContentRequest request) => new()
    {
        Title = request.Title!.Trim(),
        Description = Normalize(request.Description),
        StepByStepInstructions = Normalize(request.StepByStepInstructions),
        RelationalTags = Normalize(request.RelationalTags)
    };

    private static string? ValidateTutorial(TutorialContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return "Title is required.";
        if (request.Title.Trim().Length > 250)
            return "Title must be 250 characters or fewer.";
        if (request.Description?.Length > 5000)
            return "Description must be 5000 characters or fewer.";
        if (request.StepByStepInstructions?.Length > 30000)
            return "Step-by-step instructions must be 30000 characters or fewer.";
        if (request.RelationalTags?.Length > 1000)
            return "Tags must be 1000 characters or fewer.";
        return null;
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<TutorialContentRequest> ParseCsv(string csv)
    {
        var rows = CsvRecordParser.Parse(csv);
        if (rows.Count < 2)
            throw new FormatException("Tutorial CSV must include a header and at least one data row.");

        var headers = rows[0].Select((value, index) => (value, index))
            .Select(item => (value: item.value.Trim(), item.index));
        if (headers.Select(item => item.value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows[0].Count)
            throw new FormatException("Tutorial CSV contains duplicate column names.");
        var headerIndexes = headers
            .ToDictionary(item => item.value.Trim(), item => item.index, StringComparer.OrdinalIgnoreCase);
        if (!headerIndexes.TryGetValue("Title", out var titleIndex))
            throw new FormatException("Tutorial CSV needs a Title column.");

        string? Read(IReadOnlyList<string> row, string header) =>
            headerIndexes.TryGetValue(header, out var index) && index < row.Count ? row[index] : null;

        var tutorials = new List<TutorialContentRequest>();
        for (var rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            if (row.Count != headerIndexes.Count)
                throw new FormatException($"Tutorial CSV row {rowIndex + 1} has {row.Count} fields; expected {headerIndexes.Count}.");

            tutorials.Add(new TutorialContentRequest
            {
                Title = row[titleIndex],
                Description = Read(row, "Description"),
                StepByStepInstructions = Read(row, "StepByStepInstructions"),
                RelationalTags = Read(row, "RelationalTags")
            });
        }
        return tutorials;
    }

    // Shared by JSON imports and create requests so both paths apply the same validation rules.
    public sealed class TutorialContentRequest
    {
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? StepByStepInstructions { get; set; }
        public string? RelationalTags { get; set; }
    }

    // MatchNotice makes any fallback visible instead of silently substituting generic content.
    public sealed record TutorialSearchResult(IReadOnlyList<TutorialMatch> Tutorials, string? MatchNotice);

    // The match reason is learner-facing context, not a claim that the tutorial itself remediates the finding.
    public sealed record TutorialMatch(
        int Id,
        string? Title,
        string? Description,
        string? StepByStepInstructions,
        string? RelationalTags,
        string MatchType,
        string MatchReason,
        IReadOnlyList<LinkedExercise> LinkedExercises);

    public sealed record LinkedExercise(string Id, string Title, string Difficulty);
}
