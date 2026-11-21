using System.Text;
using System.Text.Json;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Controllers;

// Store training content server-side so authored and imported exercises are shared and survive client restarts.
[ApiController]
[Route("api/[controller]")]
public sealed class ExercisesController : ControllerBase
{
    private const long MaximumImportBytes = 5 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> Difficulties = new(StringComparer.OrdinalIgnoreCase)
    {
        "Beginner", "Intermediate", "Advanced"
    };
    private readonly AppDbContext _db;

    public ExercisesController(AppDbContext db)
    {
        _db = db;
    }

    // Stable ordering prevents the exercise list from jumping between refreshes when difficulty is unchanged.
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ExerciseDto>>> GetExercises(
        [FromQuery] string? difficulty = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(difficulty) && !Difficulties.Contains(difficulty.Trim()))
            return BadRequest(new { error = "Difficulty must be Beginner, Intermediate, or Advanced." });

        IQueryable<Exercise> query = _db.Exercises.AsNoTracking().Include(exercise => exercise.Tutorial);
        if (!string.IsNullOrWhiteSpace(difficulty))
            query = query.Where(exercise => exercise.Difficulty == difficulty.Trim());

        var exercises = await query.OrderBy(exercise => exercise.Title).ToListAsync(cancellationToken);
        return Ok(exercises.Select(ToDto).ToList());
    }

    [HttpGet("export")]
    public async Task<IActionResult> ExportExercises(
        [FromQuery] string format = "json",
        CancellationToken cancellationToken = default)
    {
        var exercises = await _db.Exercises.AsNoTracking().Include(exercise => exercise.Tutorial)
            .OrderBy(exercise => exercise.Title).ToListAsync(cancellationToken);
        var records = exercises.Select(exercise => new ExerciseContentRequest
        {
            Id = exercise.Id,
            Title = exercise.Title,
            Difficulty = exercise.Difficulty,
            Scenario = exercise.Scenario,
            Question = exercise.Question,
            Options = JsonSerializer.Deserialize<List<ExerciseOption>>(exercise.OptionsJson, JsonOptions) ?? [],
            CorrectAnswer = exercise.CorrectAnswer,
            Hint = exercise.Hint,
            Explanation = exercise.Explanation,
            ExerciseType = exercise.ExerciseType,
            ArtifactContent = exercise.ArtifactContent,
            TutorialId = exercise.TutorialId,
            TutorialTitle = exercise.Tutorial?.Title
        }).ToList();

        if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            return File(JsonSerializer.SerializeToUtf8Bytes(records, JsonOptions), "application/json", "kryvnoq-exercises.json");
        if (!string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "Format must be json or csv." });

        var headers = new[] { "Id", "Title", "Difficulty", "Scenario", "Question", "OptionsJson", "CorrectAnswer", "Hint", "Explanation", "ExerciseType", "ArtifactContent", "TutorialId", "TutorialTitle" };
        var lines = new List<string> { string.Join(',', headers) };
        lines.AddRange(records.Select(exercise => string.Join(',', new[]
        {
            exercise.Id, exercise.Title, exercise.Difficulty, exercise.Scenario, exercise.Question,
            JsonSerializer.Serialize(exercise.Options, JsonOptions), exercise.CorrectAnswer, exercise.Hint,
            exercise.Explanation, exercise.ExerciseType, exercise.ArtifactContent,
            exercise.TutorialId?.ToString(System.Globalization.CultureInfo.InvariantCulture), exercise.TutorialTitle
        }.Select(EscapeCsv))));
        return File(Encoding.UTF8.GetBytes(string.Join("\r\n", lines)), "text/csv", "kryvnoq-exercises.csv");
    }

    // The form is convenient, but all invariants are enforced here for clients that post directly to the API.
    [HttpPost]
    public async Task<IActionResult> CreateExercise(
        [FromBody] ExerciseContentRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateExercise(request);
        if (validationError is not null)
            return BadRequest(new { error = validationError });

        var (tutorial, tutorialError) = await ResolveTutorialAsync(request, cancellationToken);
        if (tutorialError is not null)
            return BadRequest(new { error = tutorialError });

        var exercise = ToEntity(request, tutorial);
        if (await _db.Exercises.AnyAsync(item => item.Id == exercise.Id, cancellationToken))
            return Conflict(new { error = $"An exercise with ID '{exercise.Id}' already exists." });

        _db.Exercises.Add(exercise);
        await _db.SaveChangesAsync(cancellationToken);
        return Created($"/api/exercises/{Uri.EscapeDataString(exercise.Id)}", ToDto(exercise));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateExercise(
        string id,
        [FromBody] ExerciseContentRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateExercise(request);
        if (validationError is not null)
            return BadRequest(new { error = validationError });

        var exercise = await _db.Exercises.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (exercise is null)
            return NotFound(new { error = "Exercise not found." });

        var (tutorial, tutorialError) = await ResolveTutorialAsync(request, cancellationToken);
        if (tutorialError is not null)
            return BadRequest(new { error = tutorialError });

        exercise.Title = request.Title!.Trim();
        exercise.Difficulty = request.Difficulty!.Trim();
        exercise.Scenario = request.Scenario!.Trim();
        exercise.Question = request.Question!.Trim();
        exercise.OptionsJson = JsonSerializer.Serialize(request.Options, JsonOptions);
        exercise.CorrectAnswer = request.CorrectAnswer!.Trim();
        exercise.ExerciseType = NormalizeExerciseType(request.ExerciseType);
        exercise.ArtifactContent = Normalize(request.ArtifactContent);
        exercise.Hint = Normalize(request.Hint);
        exercise.Explanation = request.Explanation!.Trim();
        exercise.Tutorial = tutorial;
        exercise.TutorialId = tutorial?.ID;
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(ToDto(exercise));
    }

    // Expose the canonical shape so custom training packs do not depend on hand-written documentation staying in sync.
    [HttpGet("import-template")]
    public IActionResult GetImportTemplate()
    {
        const string template = """
            [
              {
                "id": "CUSTOM-01",
                "title": "A05: Example exercise",
                "difficulty": "Beginner",
                "scenario": "A short, realistic SOC training scenario.",
                "question": "What should the analyst verify first?",
                "options": [
                  { "text": "A safe response", "feedback": "This choice reduces the stated risk." },
                  { "text": "An unsafe response", "feedback": "This choice leaves the stated risk unresolved." }
                ],
                "correctAnswer": "A safe response",
                "hint": "Review the evidence and the expected control.",
                "explanation": "Explain why the safest option is correct.",
                "exerciseType": "SingleChoice",
                "artifactContent": null,
                "tutorialTitle": "A05: Example tutorial"
              }
            ]
            """;
        return File(Encoding.UTF8.GetBytes(template), "application/json", "kryvnoq-exercise-import-template.json");
    }

    // Content packs are limited in size/count, validated as a whole, and committed together to avoid partial catalogs.
    [HttpPost("import")]
    [RequestSizeLimit(MaximumImportBytes)]
    public async Task<IActionResult> ImportExercises([FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "Choose a non-empty .json or .csv exercise file." });
        if (file.Length > MaximumImportBytes)
            return BadRequest(new { error = "Exercise imports must be 5 MB or smaller." });

        var extension = Path.GetExtension(file.FileName);
        if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "Exercise imports must use a .json or .csv file." });

        List<ExerciseContentRequest> exercises;
        try
        {
            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, true);
            var content = await reader.ReadToEndAsync(cancellationToken);
            exercises = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                ? JsonSerializer.Deserialize<List<ExerciseContentRequest>>(content, JsonOptions) ?? []
                : ParseCsv(content);
        }
        catch (JsonException ex)
        {
            return BadRequest(new { error = $"Exercise JSON is invalid: {ex.Message}" });
        }
        catch (FormatException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (exercises.Count is 0 or > 500)
            return BadRequest(new { error = "The file must contain between 1 and 500 exercises." });

        // Validate every record and ID before opening a transaction so row-level errors never leave half an import behind.
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < exercises.Count; index++)
        {
            var exercise = exercises[index];
            var validationError = ValidateExercise(exercise);
            if (validationError is not null)
                return BadRequest(new { error = $"Exercise row {index + 1}: {validationError}" });

            var id = string.IsNullOrWhiteSpace(exercise.Id) ? Guid.NewGuid().ToString("N") : exercise.Id.Trim();
            if (!ids.Add(id))
                return BadRequest(new { error = $"Exercise row {index + 1}: ID '{id}' appears more than once in the file." });
            exercise.Id = id;
        }

        var requestedIds = ids.ToArray();
        // Preflight gives a useful conflict response; the primary key still protects against a concurrent create after this check.
        if (await _db.Exercises.AnyAsync(exercise => requestedIds.Contains(exercise.Id), cancellationToken))
            return Conflict(new { error = "An exercise ID in the file already exists. Change the IDs and import again." });

        var resolvedTutorials = new List<Tutorial?>(exercises.Count);
        for (var index = 0; index < exercises.Count; index++)
        {
            var (tutorial, tutorialError) = await ResolveTutorialAsync(exercises[index], cancellationToken);
            if (tutorialError is not null)
                return BadRequest(new { error = $"Exercise row {index + 1}: {tutorialError}" });
            resolvedTutorials.Add(tutorial);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        _db.Exercises.AddRange(exercises.Select((exercise, index) => ToEntity(exercise, resolvedTutorials[index])));
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { imported = exercises.Count });
    }

    // Completion state belongs to the local learner, while exercise content is API-owned and deleted here.
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteExercise(string id, CancellationToken cancellationToken)
    {
        var exercise = await _db.Exercises.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (exercise is null)
            return NotFound(new { error = "Exercise not found." });

        _db.Exercises.Remove(exercise);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static ExerciseDto ToDto(Exercise exercise) => new(
        exercise.Id,
        exercise.Title,
        exercise.Difficulty,
        exercise.Scenario,
        exercise.Question,
        JsonSerializer.Deserialize<List<ExerciseOption>>(exercise.OptionsJson, JsonOptions) ?? [],
        exercise.CorrectAnswer,
        exercise.Hint ?? "",
        exercise.Explanation,
        exercise.TutorialId,
        exercise.Tutorial?.Title,
        exercise.ExerciseType,
        exercise.ArtifactContent);

    private static Exercise ToEntity(ExerciseContentRequest request, Tutorial? tutorial) => new()
    {
        Id = string.IsNullOrWhiteSpace(request.Id) ? Guid.NewGuid().ToString("N") : request.Id.Trim(),
        Title = request.Title!.Trim(),
        Difficulty = request.Difficulty!.Trim(),
        Scenario = request.Scenario!.Trim(),
        Question = request.Question!.Trim(),
        OptionsJson = JsonSerializer.Serialize(request.Options, JsonOptions),
        CorrectAnswer = request.CorrectAnswer!.Trim(),
        Hint = Normalize(request.Hint),
        Explanation = request.Explanation!.Trim(),
        ExerciseType = NormalizeExerciseType(request.ExerciseType),
        ArtifactContent = Normalize(request.ArtifactContent),
        Tutorial = tutorial,
        TutorialId = tutorial?.ID
    };

    private async Task<(Tutorial? Tutorial, string? Error)> ResolveTutorialAsync(
        ExerciseContentRequest request,
        CancellationToken cancellationToken)
    {
        Tutorial? tutorialById = null;
        if (request.TutorialId is int tutorialId)
        {
            if (tutorialId <= 0)
                return (null, "TutorialId must be a positive integer.");

            tutorialById = await _db.Tutorials.FirstOrDefaultAsync(item => item.ID == tutorialId, cancellationToken);
            if (tutorialById is null)
                return (null, $"Tutorial with ID '{tutorialId}' was not found.");
        }

        Tutorial? tutorialByTitle = null;
        if (!string.IsNullOrWhiteSpace(request.TutorialTitle))
        {
            var title = request.TutorialTitle.Trim();
            var matches = await _db.Tutorials
                .Where(item => item.Title != null && item.Title.ToLower() == title.ToLower())
                .Take(2)
                .ToListAsync(cancellationToken);
            if (matches.Count == 0)
                return (null, $"Tutorial titled '{title}' was not found.");
            if (matches.Count > 1)
                return (null, $"Tutorial title '{title}' is ambiguous; provide TutorialId instead.");
            tutorialByTitle = matches[0];
        }

        if (tutorialById is not null && tutorialByTitle is not null && tutorialById.ID != tutorialByTitle.ID)
            return (null, "TutorialId and TutorialTitle must refer to the same tutorial.");

        return (tutorialById ?? tutorialByTitle, null);
    }

    private static string? ValidateExercise(ExerciseContentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 250)
            return "Title is required and must be 250 characters or fewer.";
        if (string.IsNullOrWhiteSpace(request.Difficulty) || !Difficulties.Contains(request.Difficulty.Trim()))
            return "Difficulty must be Beginner, Intermediate, or Advanced.";
        if (string.IsNullOrWhiteSpace(request.Scenario) || request.Scenario.Length > 20000)
            return "Scenario is required and must be 20000 characters or fewer.";
        if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > 5000)
            return "Question is required and must be 5000 characters or fewer.";
        if (string.IsNullOrWhiteSpace(request.CorrectAnswer))
            return "CorrectAnswer is required.";
        if (string.IsNullOrWhiteSpace(request.Explanation) || request.Explanation.Length > 10000)
            return "Explanation is required and must be 10000 characters or fewer.";
        if (request.Hint?.Length > 5000)
            return "Hint must be 5000 characters or fewer.";
        if (request.ArtifactContent?.Length > 100000)
            return "ArtifactContent must be 100000 characters or fewer.";
        if (request.Id?.Length > 100)
            return "ID must be 100 characters or fewer.";
        if (request.Options is not { Count: >= 2 and <= 12 })
            return "Provide between 2 and 12 answer options.";
        if (request.Options.Any(option => string.IsNullOrWhiteSpace(option.Text) || option.Text.Length > 2000 ||
                                          string.IsNullOrWhiteSpace(option.Feedback) || option.Feedback.Length > 5000))
            return "Every option needs answer text (up to 2000 characters) and feedback (up to 5000 characters).";
        if (request.Options.Select(option => option.Text.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Options.Count)
            return "Answer option text must be unique.";
        var type = NormalizeExerciseType(request.ExerciseType);
        if (!TrainingCatalogSeedData.ExerciseTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
            return "ExerciseType must be SingleChoice, MultiSelect, OrderedSteps, or ArtifactAnalysis.";
        var answers = request.CorrectAnswer.Split(" || ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (type == "MultiSelect")
        {
            if (answers.Length < 2 || answers.Distinct(StringComparer.Ordinal).Count() != answers.Length ||
                answers.Any(answer => !request.Options.Any(option => string.Equals(option.Text.Trim(), answer, StringComparison.Ordinal))))
                return "MultiSelect CorrectAnswer must contain at least two exact option texts separated by ' || '.";
        }
        else if (type == "OrderedSteps")
        {
            if (answers.Length != request.Options.Count ||
                !answers.SequenceEqual(request.Options.Select(option => option.Text.Trim()), StringComparer.Ordinal))
                return "OrderedSteps CorrectAnswer must list every option in the correct order, separated by ' || '.";
        }
        else if (answers.Length != 1 || !request.Options.Any(option => string.Equals(
                     option.Text.Trim(), request.CorrectAnswer.Trim(), StringComparison.Ordinal)))
            return "CorrectAnswer must exactly match one option's text.";

        if (type == "ArtifactAnalysis" && string.IsNullOrWhiteSpace(request.ArtifactContent))
            return "ArtifactAnalysis exercises require ArtifactContent.";
        return null;
    }

    private static string NormalizeExerciseType(string? type)
    {
        var value = string.IsNullOrWhiteSpace(type) ? "SingleChoice" : type.Trim();
        return TrainingCatalogSeedData.ExerciseTypes.FirstOrDefault(allowed =>
            string.Equals(allowed, value, StringComparison.OrdinalIgnoreCase)) ?? value;
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string EscapeCsv(string? value) => $"\"{(value ?? "").Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static List<ExerciseContentRequest> ParseCsv(string csv)
    {
        var rows = CsvRecordParser.Parse(csv);
        if (rows.Count < 2)
            throw new FormatException("Exercise CSV must include a header and at least one data row.");

        var headers = rows[0].Select((value, index) => (value: value.Trim(), index));
        if (headers.Select(item => item.value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows[0].Count)
            throw new FormatException("Exercise CSV contains duplicate column names.");
        var headerIndexes = headers
            .ToDictionary(item => item.value.Trim(), item => item.index, StringComparer.OrdinalIgnoreCase);
        var requiredHeaders = new[] { "Title", "Difficulty", "Scenario", "Question", "OptionsJson", "CorrectAnswer", "Explanation" };
        var missingHeader = requiredHeaders.FirstOrDefault(header => !headerIndexes.ContainsKey(header));
        if (missingHeader is not null)
            throw new FormatException($"Exercise CSV needs a {missingHeader} column.");

        string Read(IReadOnlyList<string> row, string header) =>
            headerIndexes.TryGetValue(header, out var index) && index < row.Count ? row[index] : "";

        var exercises = new List<ExerciseContentRequest>();
        for (var rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            if (row.Count != headerIndexes.Count)
                throw new FormatException($"Exercise CSV row {rowIndex + 1} has {row.Count} fields; expected {headerIndexes.Count}.");

            List<ExerciseOption> options;
            try
            {
                options = JsonSerializer.Deserialize<List<ExerciseOption>>(Read(row, "OptionsJson"), JsonOptions) ?? [];
            }
            catch (JsonException ex)
            {
                throw new FormatException($"Exercise CSV row {rowIndex + 1} has invalid OptionsJson: {ex.Message}");
            }

            exercises.Add(new ExerciseContentRequest
            {
                Id = Read(row, "Id"),
                Title = Read(row, "Title"),
                Difficulty = Read(row, "Difficulty"),
                Scenario = Read(row, "Scenario"),
                Question = Read(row, "Question"),
                Options = options,
                CorrectAnswer = Read(row, "CorrectAnswer"),
                Hint = Read(row, "Hint"),
                Explanation = Read(row, "Explanation"),
                ExerciseType = NormalizeExerciseType(Read(row, "ExerciseType")),
                ArtifactContent = Read(row, "ArtifactContent"),
                TutorialId = ParseTutorialId(Read(row, "TutorialId"), rowIndex + 1),
                TutorialTitle = Read(row, "TutorialTitle")
            });
        }
        return exercises;
    }

    private static int? ParseTutorialId(string value, int rowNumber)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (int.TryParse(value, out var tutorialId) && tutorialId > 0)
            return tutorialId;
        throw new FormatException($"Exercise CSV row {rowNumber} has an invalid TutorialId.");
    }

    // Keep option feedback in the response so every wrong answer can teach a concrete safety consequence.
    public sealed record ExerciseDto(
        string Id,
        string Title,
        string Difficulty,
        string Scenario,
        string Question,
        IReadOnlyList<ExerciseOption> Options,
        string CorrectAnswer,
        string Hint,
        string Explanation,
        int? TutorialId,
        string? RelatedTutorialTitle,
        string ExerciseType,
        string? ArtifactContent);

    // Used by both create and import endpoints to prevent divergent validation between the two authoring paths.
    public sealed class ExerciseContentRequest
    {
        public string? Id { get; set; }
        public string? Title { get; set; }
        public string? Difficulty { get; set; }
        public string? Scenario { get; set; }
        public string? Question { get; set; }
        public List<ExerciseOption>? Options { get; set; }
        public string? CorrectAnswer { get; set; }
        public string? Hint { get; set; }
        public string? Explanation { get; set; }
        public string? ExerciseType { get; set; } = "SingleChoice";
        public string? ArtifactContent { get; set; }
        public int? TutorialId { get; set; }
        public string? TutorialTitle { get; set; }
    }
}
