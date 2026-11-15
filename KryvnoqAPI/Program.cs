using Microsoft.EntityFrameworkCore;

public partial class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddControllers();
        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        builder.Services.AddOpenApi();

        // Configure Entity Framework Core DbContext (use SQLite by default).
        // Ensure Microsoft.EntityFrameworkCore and provider packages are referenced in the project file.
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=app.db";
        builder.Services.AddDbContext<KryvnoqAPI.Data.AppDbContext>(options => options.UseSqlite(connectionString));

        // Register application services
        builder.Services.AddScoped<KryvnoqAPI.Services.INessusParser, KryvnoqAPI.Services.NessusParserService>();
        builder.Services.AddHttpClient<KryvnoqAPI.Services.IOllamaTutorService, KryvnoqAPI.Services.OllamaTutorService>(
            client => client.Timeout = TimeSpan.FromMinutes(5));

        var app = builder.Build();

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KryvnoqAPI.Data.AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await KryvnoqAPI.Data.DatabaseSchemaInitializer.EnsureCurrentAsync(db);
            await KryvnoqAPI.Services.TutorialCatalogSeeder.SeedAsync(db);
            await KryvnoqAPI.Services.ExerciseCatalogSeeder.SeedAsync(db);
        }

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        app.UseHttpsRedirection();

        app.UseAuthorization();

        app.MapControllers();

        app.Run();
    }
}