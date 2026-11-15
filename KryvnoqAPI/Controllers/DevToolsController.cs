using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Controllers
{
    // These destructive/test endpoints are guarded by environment checks and should never become production workflows.
    [ApiController]
    [Route("api/[controller]")]
    public class DevToolsController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly ILogger<DevToolsController> _logger;
        private readonly IWebHostEnvironment _env;

        public DevToolsController(AppDbContext db, ILogger<DevToolsController> logger, IWebHostEnvironment env)
        {
            _db = db;
            _logger = logger;
            _env = env;
        }

        // Counts are diagnostic only; avoid using this endpoint to drive user-facing data decisions.
        [HttpGet("counts")]
        public IActionResult GetCounts()
        {
            try
            {
                var vulnerabilityCount = _db.Vulnerabilities?.Count() ?? 0;
                var tutorialCount = _db.Tutorials?.Count() ?? 0;
                var exerciseCount = _db.Exercises?.Count() ?? 0;
                return Ok(new
                {
                    IsDevelopment = _env.IsDevelopment(),
                    VulnerabilityCount = vulnerabilityCount,
                    TutorialCount = tutorialCount,
                    ExerciseCount = exerciseCount
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read DB counts");
                return StatusCode(500, new { error = "Could not read database counts", detail = ex.Message });
            }
        }

        [HttpPost("reset-training")]
        public async Task<IActionResult> ResetTrainingCatalog(CancellationToken cancellationToken)
        {
            if (!_env.IsDevelopment())
                return BadRequest(new { error = "Training catalog reset is allowed only in Development environment." });

            try
            {
                await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
                await _db.Database.ExecuteSqlRawAsync("DELETE FROM \"Exercises\";", cancellationToken);
                await _db.Database.ExecuteSqlRawAsync("DELETE FROM \"Tutorials\";", cancellationToken);
                await ResetTutorialSequenceAsync(cancellationToken);
                _db.ChangeTracker.Clear();
                await TutorialCatalogSeeder.SeedAsync(_db);
                await ExerciseCatalogSeeder.SeedAsync(_db, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return Ok(new
                {
                    message = "Training catalog reset to defaults.",
                    TutorialCount = await _db.Tutorials.CountAsync(cancellationToken),
                    ExerciseCount = await _db.Exercises.CountAsync(cancellationToken)
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Training catalog reset failed");
                return StatusCode(500, new { error = "Failed to reset training catalog", detail = ex.Message });
            }
        }

        [HttpPost("seed-sample-scan")]
        public async Task<IActionResult> SeedSampleScan(CancellationToken cancellationToken)
        {
            if (!_env.IsDevelopment())
                return BadRequest(new { error = "Sample scan data is allowed only in Development environment." });

            try
            {
                var samples = CreateSampleFindings();
                var knownKeys = await _db.Vulnerabilities
                    .Select(item => item.DeduplicationKey)
                    .ToHashSetAsync(cancellationToken);
                var newFindings = samples
                    .Where(item => !knownKeys.Contains(item.DeduplicationKey))
                    .ToList();
                await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
                _db.Vulnerabilities.AddRange(newFindings);
                await _db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return Ok(new { message = "Sample scan findings loaded.", Imported = newFindings.Count, Duplicate = samples.Count - newFindings.Count });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Sample scan seed failed");
                return StatusCode(500, new { error = "Failed to load sample scan findings", detail = ex.Message });
            }
        }

        // EnsureDeleted is intentionally available only to developers because it destroys local database content.
        [HttpPost("reset")]
        public async Task<IActionResult> ResetDatabase()
        {
            if (!_env.IsDevelopment())
            {
                return BadRequest(new { error = "Database reset is allowed only in Development environment." });
            }

            try
            {
                await _db.Database.EnsureDeletedAsync();
                await _db.Database.EnsureCreatedAsync();
                return Ok(new { message = "Database reset: schema recreated." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database reset failed");
                return StatusCode(500, new { error = "Failed to reset database", detail = ex.Message });
            }
        }

        private static List<Vulnerability> CreateSampleFindings()
        {
            var samples = new (string Host, string PluginId, string PluginName, string Cve, string Severity,
                string Description, string Evidence, string Remediation)[]
            {
                ("demo-access.example.test", "DEMO-A01-001", "A01 Broken access control: Exchange SSRF exposure", "CVE-2021-26855", "Critical",
                    "DEMO DATA — A01 access-control example based on a public Exchange SSRF advisory.",
                    "Synthetic check: the management endpoint accepted a request without the expected authorization context.",
                    "Apply the vendor security update, restrict management access, and verify authorization boundaries."),
                ("demo-config.example.test", "DEMO-A02-001", "A02 Security misconfiguration: exposed VPN portal", "CVE-2019-11510", "High",
                    "DEMO DATA — A02 configuration example based on a public VPN appliance advisory.",
                    "Synthetic check: the demonstration portal is reachable from a network segment that should be restricted.",
                    "Apply the vendor update, restrict portal exposure, and review the appliance security configuration."),
                ("demo-supply.example.test", "DEMO-A03-001", "A03 Software supply chain: vulnerable logging component", "CVE-2021-44228", "Critical",
                    "DEMO DATA — A03 dependency example based on the Log4j vulnerability advisory.",
                    "Synthetic inventory: a demonstration dependency manifest lists an affected Log4j version.",
                    "Upgrade to a supported fixed component version and verify all packaged and transitive copies."),
                ("demo-crypto.example.test", "DEMO-A04-001", "A04 Cryptographic failures: TLS library exposure", "CVE-2014-0160", "High",
                    "DEMO DATA — A04 cryptography example based on the Heartbleed advisory.",
                    "Synthetic check: the training endpoint is configured to represent an affected TLS library.",
                    "Upgrade the TLS library, rotate potentially exposed credentials and keys, and verify the deployed version."),
                ("demo-injection.example.test", "DEMO-A05-001", "A05 Injection: unsafe request parsing", "CVE-2017-5638", "High",
                    "DEMO DATA — A05 injection example based on the Apache Struts advisory.",
                    "Synthetic check: the training service represents an affected request parser and does not execute a payload.",
                    "Apply the vendor update, inventory affected deployments, and validate request handling with safe tests.")
            };

            return samples.Select(sample =>
            {
                var finding = new Vulnerability
                {
                    Host = sample.Host,
                    PluginId = sample.PluginId,
                    PluginName = sample.PluginName,
                    CVE = sample.Cve,
                    Severity = sample.Severity,
                    Status = "Active",
                    Description = sample.Description,
                    Evidence = sample.Evidence,
                    Remediation = sample.Remediation
                };
                finding.DeduplicationKey = Vulnerability.CreateDeduplicationKey(finding.Host, finding.PluginId, finding.CVE);
                return finding;
            }).ToList();
        }

        private async Task ResetTutorialSequenceAsync(CancellationToken cancellationToken)
        {
            await using var command = _db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'sqlite_sequence' LIMIT 1;";
            if (await command.ExecuteScalarAsync(cancellationToken) is not null)
                await _db.Database.ExecuteSqlRawAsync("DELETE FROM sqlite_sequence WHERE name = 'Tutorials';", cancellationToken);
        }

        // Sample rows are opt-in so automated startup never pollutes a real analyst's imported scan data.
        [HttpPost("seed")]
        public async Task<IActionResult> SeedSampleData()
        {
            if (!_env.IsDevelopment())
            {
                return BadRequest(new { error = "Seeding allowed only in Development environment." });
            }

            try
            {
                _db.Tutorials.Add(new Tutorial { Title = "Getting Started", Description = "Welcome to Kryvnoq" });
                var vulnerability = new Vulnerability
                {
                    CVE = "CVE-0000-0001",
                    PluginId = "0",
                    PluginName = "Example finding",
                    Host = "example.local",
                    Severity = "High",
                    Status = "Active",
                    Remediation = "Apply patch"
                };
                vulnerability.DeduplicationKey = Vulnerability.CreateDeduplicationKey(
                    vulnerability.Host,
                    vulnerability.PluginId,
                    vulnerability.CVE);
                var existing = _db.Vulnerabilities.Any(v => v.DeduplicationKey == vulnerability.DeduplicationKey);
                if (!existing)
                    _db.Vulnerabilities.Add(vulnerability);
                await _db.SaveChangesAsync();
                return Ok(new { message = "Seeded sample data." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Seeding failed");
                return StatusCode(500, new { error = "Failed to seed data", detail = ex.Message });
            }
        }
    }
}
