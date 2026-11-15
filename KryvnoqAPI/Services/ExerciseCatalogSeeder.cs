using KryvnoqAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Services;

// Built-in content is a first-run baseline, not a reset policy for user-managed training material.
public static class ExerciseCatalogSeeder
{
    // Do not upsert the catalog on every startup: that would silently restore exercises an instructor deleted.
    public static async Task SeedAsync(AppDbContext database, CancellationToken cancellationToken = default)
    {
        var tutorials = await database.Tutorials.ToListAsync(cancellationToken);
        var tutorialIdsByCode = tutorials
            .SelectMany(tutorial => (tutorial.RelationalTags ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(tag => tag.Length == 3 && tag.StartsWith("A", StringComparison.OrdinalIgnoreCase))
                .Select(tag => (Code: tag.ToUpperInvariant(), tutorial.ID)))
            .GroupBy(item => item.Code)
            .ToDictionary(group => group.Key, group => group.First().ID, StringComparer.OrdinalIgnoreCase);

        var existingExercises = await database.Exercises.ToListAsync(cancellationToken);
        if (existingExercises.Count == 0)
        {
            database.Exercises.AddRange(ExerciseCatalog.All.Select(exercise => new Models.Exercise
            {
                Id = exercise.Id,
                Title = exercise.Title,
                Difficulty = exercise.Difficulty,
                Scenario = exercise.Scenario,
                Question = exercise.Question,
                OptionsJson = exercise.OptionsJson,
                CorrectAnswer = exercise.CorrectAnswer,
                Hint = exercise.Hint,
                Explanation = exercise.Explanation,
                TutorialId = tutorialIdsByCode.GetValueOrDefault(exercise.Id)
            }));
            await database.SaveChangesAsync(cancellationToken);
            return;
        }

        var starterIds = ExerciseCatalog.All.Select(exercise => exercise.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var exercise in existingExercises.Where(item => starterIds.Contains(item.Id) && item.TutorialId is null))
        {
            if (!tutorialIdsByCode.TryGetValue(exercise.Id, out var tutorialId))
                continue;

            exercise.TutorialId = tutorialId;
            changed = true;
        }

        if (changed)
            await database.SaveChangesAsync(cancellationToken);
    }
}
