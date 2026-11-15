using System.Text;
using KryvnoqAPI.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Controllers;

// Data export and backup are explicit user actions so analysts can keep portable records before clearing local findings.
[ApiController]
[Route("api/data")]
public sealed class DataManagementController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;

    public DataManagementController(AppDbContext db, IConfiguration configuration)
    {
        _db = db;
        _configuration = configuration;
    }

    // Quote every field because scanner descriptions and evidence commonly contain commas, quotes, and line breaks.
    [HttpGet("export")]
    public async Task<IActionResult> ExportVulnerabilities(CancellationToken cancellationToken)
    {
        var vulnerabilities = await _db.Vulnerabilities.AsNoTracking()
            .OrderBy(v => v.ID)
            .ToListAsync(cancellationToken);
        var csv = new StringBuilder("ID,PluginId,PluginName,CVE,Host,Severity,Status,Description,Evidence,Remediation,TriageNote\r\n");
        foreach (var vulnerability in vulnerabilities)
        {
            csv.Append(vulnerability.ID).Append(',')
                .Append(Csv(vulnerability.PluginId)).Append(',')
                .Append(Csv(vulnerability.PluginName)).Append(',')
                .Append(Csv(vulnerability.CVE)).Append(',')
                .Append(Csv(vulnerability.Host)).Append(',')
                .Append(Csv(vulnerability.Severity)).Append(',')
                .Append(Csv(vulnerability.Status)).Append(',')
                .Append(Csv(vulnerability.Description)).Append(',')
                .Append(Csv(vulnerability.Evidence)).Append(',')
                .Append(Csv(vulnerability.Remediation)).Append(',')
                .Append(Csv(vulnerability.TriageNote)).Append("\r\n");
        }

        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "kryvnoq-vulnerabilities.csv");
    }

    // SQLite's backup API produces a consistent snapshot even when the source database is open for normal use.
    [HttpGet("backup")]
    public async Task<IActionResult> BackupDatabase(CancellationToken cancellationToken)
    {
        var connectionString = _configuration.GetConnectionString("DefaultConnection") ?? "Data Source=app.db";
        var tempPath = Path.Combine(Path.GetTempPath(), $"kryvnoq-backup-{Guid.NewGuid():N}.db");
        await using (var source = new SqliteConnection(connectionString))
        await using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = tempPath,
            Pooling = false
        }.ToString()))
        {
            await source.OpenAsync(cancellationToken);
            await destination.OpenAsync(cancellationToken);
            source.BackupDatabase(destination);
        }

        var backup = await System.IO.File.ReadAllBytesAsync(tempPath, cancellationToken);
        System.IO.File.Delete(tempPath);
        return File(backup, "application/vnd.sqlite3", "kryvnoq-backup.db");
    }

    // Reset the sequence in the same transaction so failure cannot leave deletion and ID state out of sync.
    [HttpDelete("vulnerabilities")]
    public async Task<IActionResult> ClearVulnerabilities(CancellationToken cancellationToken)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var count = await _db.Vulnerabilities.ExecuteDeleteAsync(cancellationToken);
        await _db.Database.ExecuteSqlRawAsync(
            "DELETE FROM sqlite_sequence WHERE name = 'Vulnerabilities'",
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { deleted = count });
    }

    private static string Csv(string? value) => $"\"{(value ?? string.Empty).Replace("\"", "\"\"")}\"";
}
