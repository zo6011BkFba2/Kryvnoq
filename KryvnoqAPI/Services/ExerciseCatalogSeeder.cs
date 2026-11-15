using KryvnoqAPI.Data;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Services;

public static class ExerciseCatalogSeeder
{
    public static async Task SeedAsync(AppDbContext database, CancellationToken cancellationToken = default)
    {
        if (await database.Exercises.AnyAsync(cancellationToken))
            return;

        database.Exercises.AddRange(ExerciseCatalog.All);
        await database.SaveChangesAsync(cancellationToken);
    }
}
