using Microsoft.EntityFrameworkCore;
using Kryvnoq.Data;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();

// Configure Entity Framework Core DbContext (using SQLite by default).
// Ensure you have the Microsoft.EntityFrameworkCore.Sqlite package installed.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=app.db";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
// Register the Nessus parser service
builder.Services.AddScoped<Kryvnoq.Services.INessusParser, Kryvnoq.Services.NessusParserService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthorization();

// Redirect root URL to Dashboard as the application's landing page
app.MapGet("/", context =>
{
    context.Response.Redirect("/Dashboard");
    return System.Threading.Tasks.Task.CompletedTask;
});

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

// Ensure the database and tables exist on startup. This uses EnsureCreated for
// simple scenarios where migrations are not being used. For production, prefer
// using EF Core migrations (Database.Migrate) and proper deployment workflows.
using (var scope = app.Services.CreateScope())
{
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Failed to ensure database is created");
        // Let the app continue to run; uploads will fail until DB is available.
    }
}

app.Run();
