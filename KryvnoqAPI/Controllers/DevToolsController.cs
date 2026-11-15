using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;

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
                return Ok(new { IsDevelopment = _env.IsDevelopment(), VulnerabilityCount = vulnerabilityCount, TutorialCount = tutorialCount });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read DB counts");
                return StatusCode(500, new { error = "Could not read database counts", detail = ex.Message });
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
