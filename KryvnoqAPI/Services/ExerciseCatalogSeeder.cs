using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Services;

// Built-in content is a first-run baseline, not a reset policy for user-managed training material.
public static class ExerciseCatalogSeeder
{
    // Do not upsert the catalog on every startup: that would silently restore exercises an instructor deleted.
    public static async Task SeedAsync(AppDbContext database, CancellationToken cancellationToken = default)
    {
        var catalog = await TrainingCatalogSeedData.LoadAsync(cancellationToken: cancellationToken);
        var tutorials = await database.Tutorials.ToListAsync(cancellationToken);
        var tutorialsByTitle = tutorials
            .Where(tutorial => !string.IsNullOrWhiteSpace(tutorial.Title))
            .GroupBy(tutorial => tutorial.Title!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().ID, StringComparer.OrdinalIgnoreCase);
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
            database.Exercises.AddRange(catalog.Exercises!.Select(exercise => new Exercise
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
                TutorialId = ResolveTutorialId(exercise, tutorialsByTitle, tutorialIdsByCode)
            }));
            await database.SaveChangesAsync(cancellationToken);
            return;
        }

        var starterIds = catalog.Exercises!.Select(exercise => exercise.Id!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var exercise in existingExercises.Where(item => starterIds.Contains(item.Id) && item.TutorialId is null))
        {
            var seedExercise = catalog.Exercises.First(item => string.Equals(item.Id, exercise.Id, StringComparison.OrdinalIgnoreCase));
            var tutorialId = ResolveTutorialId(seedExercise, tutorialsByTitle, tutorialIdsByCode);
            if (tutorialId is null)
                continue;

            exercise.TutorialId = tutorialId;
            changed = true;
        }

        if (changed)
            await database.SaveChangesAsync(cancellationToken);
    }

    private static int? ResolveTutorialId(
        ExerciseSeedData exercise,
        IReadOnlyDictionary<string, int> tutorialsByTitle,
        IReadOnlyDictionary<string, int> tutorialIdsByCode)
    {
        if (!string.IsNullOrWhiteSpace(exercise.TutorialTitle) && tutorialsByTitle.TryGetValue(exercise.TutorialTitle.Trim(), out var tutorialId))
            return tutorialId;

        var code = exercise.Id?.Split('-', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? exercise.Id;
        return code is not null && tutorialIdsByCode.TryGetValue(code, out tutorialId) ? tutorialId : null;
    }
}
