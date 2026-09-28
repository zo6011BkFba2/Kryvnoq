using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Kryvnoq.Data;
using Kryvnoq.Models;

namespace Kryvnoq.Pages
{
    public class DevToolsModel : PageModel
    {
        private readonly AppDbContext _db;
        private readonly ILogger<DevToolsModel> _logger;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;

        public DevToolsModel(AppDbContext db, ILogger<DevToolsModel> logger, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env)
        {
            _db = db;
            _logger = logger;
            _env = env;
        }

        public bool IsDevelopment { get; set; }
        public string? Message { get; set; }
        public int VulnerabilityCount { get; set; }
        public int TutorialCount { get; set; }

        public void OnGet()
        {
            IsDevelopment = _env.IsDevelopment();
            try
            {
                VulnerabilityCount = _db.Vulnerabilities?.Count() ?? 0;
                TutorialCount = _db.Tutorials?.Count() ?? 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read DB counts");
                Message = "Could not read database counts: " + ex.Message;
            }
        }

        public async Task<IActionResult> OnPostResetAsync()
        {
            if (!_env.IsDevelopment())
            {
                Message = "Database reset is allowed only in Development environment.";
                return Page();
            }

            try
            {
                await _db.Database.EnsureDeletedAsync();
                await _db.Database.EnsureCreatedAsync();
                Message = "Database reset: schema recreated.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database reset failed");
                Message = "Failed to reset database: " + ex.Message;
            }

            OnGet();
            return Page();
        }

        public async Task<IActionResult> OnPostSeedAsync()
        {
            if (!_env.IsDevelopment())
            {
                Message = "Seeding allowed only in Development environment.";
                return Page();
            }

            try
            {
                // Add a couple sample records
                _db.Tutorials.Add(new Tutorial { Title = "Getting Started", Description = "Welcome to Kryvnoq" });
                _db.Vulnerabilities.Add(new Vulnerability { CVE = "CVE-0000-0001", Host = "example.local", Severity = "High", Status = "Open", Mitigation = "Apply patch" });
                await _db.SaveChangesAsync();
                Message = "Seeded sample data.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Seeding failed");
                Message = "Failed to seed data: " + ex.Message;
            }

            OnGet();
            return Page();
        }
    }
}
