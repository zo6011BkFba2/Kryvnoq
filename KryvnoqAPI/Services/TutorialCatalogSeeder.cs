using KryvnoqAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Services;

// The initial tutorial set gives a new installation usable general references before any imports or authoring.
public static class TutorialCatalogSeeder
{
    // Seed-on-empty preserves local edits and deliberate deletions across application restarts.
    public static async Task SeedAsync(AppDbContext database, CancellationToken cancellationToken = default)
    {
        if (await database.Tutorials.AnyAsync(cancellationToken))
            return;

        var catalog = await TrainingCatalogSeedData.LoadAsync(cancellationToken: cancellationToken);
        database.Tutorials.AddRange(catalog.Tutorials!.Select(tutorial => new KryvnoqAPI.Models.Tutorial
        {
            Title = tutorial.Title,
            Description = tutorial.Description,
            StepByStepInstructions = tutorial.StepByStepInstructions,
            RelationalTags = tutorial.RelationalTags
        }));
        await database.SaveChangesAsync(cancellationToken);
    }
}
