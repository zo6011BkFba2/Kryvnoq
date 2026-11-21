using System.Text.Json;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Services;

public sealed class TrainingCatalogSeedData
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public static readonly string[] ExerciseTypes = ["SingleChoice", "MultiSelect", "OrderedSteps", "ArtifactAnalysis"];

    public List<TutorialSeedData>? Tutorials { get; init; }
    public List<ExerciseSeedData>? Exercises { get; init; }

    public static async Task<TrainingCatalogSeedData> LoadAsync(
        string? filePath = null,
        CancellationToken cancellationToken = default)
    {
        filePath ??= Path.Combine(AppContext.BaseDirectory, "SeedData", "training-catalog.json");
        var json = await File.ReadAllTextAsync(filePath, cancellationToken);
        var catalog = JsonSerializer.Deserialize<TrainingCatalogSeedData>(json, JsonOptions)
            ?? throw new InvalidDataException($"Training seed data at '{filePath}' is empty.");

        catalog.Validate(filePath);
        return catalog;
    }

    public static string SerializeOptions(IReadOnlyList<ExerciseOption> options) =>
        JsonSerializer.Serialize(options, JsonOptions);

    public void Validate(string filePath)
    {
        if (Tutorials is null || Exercises is null)
            throw new InvalidDataException($"Training seed data at '{filePath}' must contain 'tutorials' and 'exercises' arrays.");

        if (Tutorials.Any(item => string.IsNullOrWhiteSpace(item.Title)))
            throw new InvalidDataException($"Every tutorial in '{filePath}' must have a title.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exercise in Exercises)
        {
            if (string.IsNullOrWhiteSpace(exercise.Id) || !ids.Add(exercise.Id))
                throw new InvalidDataException($"Every exercise in '{filePath}' must have a unique, non-empty id.");
            if (string.IsNullOrWhiteSpace(exercise.Title) || string.IsNullOrWhiteSpace(exercise.Difficulty) ||
                string.IsNullOrWhiteSpace(exercise.Scenario) || string.IsNullOrWhiteSpace(exercise.Question) ||
                string.IsNullOrWhiteSpace(exercise.CorrectAnswer) || string.IsNullOrWhiteSpace(exercise.Explanation))
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' is missing required content.");
            if (!new[] { "Beginner", "Intermediate", "Advanced" }.Contains(exercise.Difficulty, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' has an unsupported difficulty.");
            exercise.ExerciseType = string.IsNullOrWhiteSpace(exercise.ExerciseType) ? "SingleChoice" : exercise.ExerciseType.Trim();
            if (!ExerciseTypes.Contains(exercise.ExerciseType, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' has unsupported type '{exercise.ExerciseType}'.");
            if (exercise.Options is null || exercise.Options.Count < 2 ||
                exercise.Options.Any(option => option is null || string.IsNullOrWhiteSpace(option.Text) || string.IsNullOrWhiteSpace(option.Feedback)) ||
                exercise.Options.Select(option => option.Text).Distinct(StringComparer.Ordinal).Count() != exercise.Options.Count)
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' must have at least two unique options with feedback.");
            var correctAnswers = exercise.CorrectAnswer.Split(" || ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (exercise.ExerciseType.Equals("MultiSelect", StringComparison.OrdinalIgnoreCase))
            {
                if (correctAnswers.Length < 2 || correctAnswers.Distinct(StringComparer.Ordinal).Count() != correctAnswers.Length ||
                    correctAnswers.Any(answer => !exercise.Options.Any(option => string.Equals(option.Text, answer, StringComparison.Ordinal))))
                    throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' must list at least two exact valid answers separated by ' || '.");
            }
            else if (exercise.ExerciseType.Equals("OrderedSteps", StringComparison.OrdinalIgnoreCase))
            {
                if (correctAnswers.Length != exercise.Options.Count ||
                    !correctAnswers.SequenceEqual(exercise.Options.Select(option => option.Text), StringComparer.Ordinal))
                    throw new InvalidDataException($"OrderedSteps exercise '{exercise.Id}' must store every option in the correct order in CorrectAnswer, separated by ' || '.");
            }
            else if (correctAnswers.Length != 1 || !exercise.Options.Any(option => string.Equals(option.Text, exercise.CorrectAnswer, StringComparison.Ordinal)))
            {
                throw new InvalidDataException($"Exercise '{exercise.Id}' in '{filePath}' has a correct answer that does not match one option.");
            }

            if (exercise.ExerciseType.Equals("ArtifactAnalysis", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(exercise.ArtifactContent))
                throw new InvalidDataException($"ArtifactAnalysis exercise '{exercise.Id}' in '{filePath}' requires ArtifactContent.");
        }
    }
}

public sealed class TutorialSeedData
{
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string? StepByStepInstructions { get; init; }
    public string? RelationalTags { get; init; }
}

public sealed class ExerciseSeedData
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
    public string? TutorialTitle { get; set; }
}
