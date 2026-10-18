using Microsoft.EntityFrameworkCore;
using Kryvnoq.Data;
using System.Text;
using System.Text.Json;
var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();

// HttpClient for calling local Ollama API (used by the in-dashboard AI copilot)
builder.Services.AddHttpClient("ollama", c =>
{
    c.BaseAddress = new Uri(builder.Configuration["Ollama:BaseUrl"] ?? "http://localhost:11434");
    // Increase timeout to avoid premature cancellation for longer-running requests.
    c.Timeout = TimeSpan.FromMinutes(5);
});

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

// Minimal proxy endpoint for local Ollama model (gemma4-optimized:latest)
app.MapPost("/api/ai/chat", async (HttpContext http, IHttpClientFactory clientFactory, IConfiguration cfg) =>
{
    // Read request JSON body { prompt: "..." }
    using var doc = await JsonDocument.ParseAsync(http.Request.Body);
    if (!doc.RootElement.TryGetProperty("prompt", out var p))
    {
        return Results.BadRequest(new { error = "Missing 'prompt' in request body" });
    }
    var prompt = p.GetString() ?? string.Empty;

    var model = cfg["Ollama:Model"] ?? "gemma4-optimized:latest";

    var payload = new { model = model, prompt = prompt };
    var client = clientFactory.CreateClient("ollama");
    using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

    // Forward request to local Ollama /api/generate endpoint
    try
    {
        // Pass the ASP.NET request cancellation token so aborting the client request
        // (e.g. via AbortController in the browser) will cancel the outbound Ollama call
        using var resp = await client.PostAsync("/api/generate", content, http.RequestAborted);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync();
            return Results.StatusCode((int)resp.StatusCode);
        }

        var body = await resp.Content.ReadAsStringAsync();


    // Ollama may stream newline-delimited JSON objects. Parse each line and
    // concatenate any 'response' fields into a single plain-text reply.
    var sb = new StringBuilder();
    var lines = body.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
    foreach (var line in lines)
    {
        try
        {
            using var jd = JsonDocument.Parse(line);
            if (jd.RootElement.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.String)
            {
                sb.Append(r.GetString());
            }
            else if (jd.RootElement.TryGetProperty("thinking", out var t) && t.ValueKind == JsonValueKind.String)
            {
                // optional: ignore 'thinking' fragments or include if desired
            }
        }
        catch
        {
            // if line is not JSON, append raw line
            sb.Append(line);
        }
    }

    var reply = sb.ToString();
    // Return plain text to the client; client JS expects text.
    return Results.Content(reply, "text/plain");
    }
    catch (OperationCanceledException)
    {
        // The request was cancelled (client disconnected/aborted). Return 499 (Client Closed Request)
        return Results.StatusCode(499);
    }
    catch (Exception)
    {
        // Unexpected error communicating with Ollama
        return Results.StatusCode(502);
    }
});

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
