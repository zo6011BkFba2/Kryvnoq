using KryvnoqAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Services;

// Built-in content is a first-run baseline, not a reset policy for user-managed training material.
public static class ExerciseCatalogSeeder
{
    // Do not upsert the catalog on every startup: that would silently restore exercises an instructor deleted.
    public static async Task SeedAsync(AppDbContext database, CancellationToken cancellationToken = default)
    {
        if (await database.Exercises.AnyAsync(cancellationToken))
            return;

        database.Exercises.AddRange(ExerciseCatalog.All);
        await database.SaveChangesAsync(cancellationToken);
    }
}
