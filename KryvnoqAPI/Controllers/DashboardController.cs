using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;

namespace KryvnoqAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class DashboardController : ControllerBase
    {
        private readonly AppDbContext _db;

        public DashboardController(AppDbContext db)
        {
            _db = db;
        }

        [HttpGet("summary")]
        public async Task<IActionResult> GetSummary()
        {
            // Load latest vulnerabilities; limit to 200 for performance
            var vulnerabilities = await _db.Vulnerabilities
                .AsNoTracking()
                .OrderByDescending(v => v.ID)
                .Take(200)
                .ToListAsync();

            // Compute severity counts
            var severityGroups = await _db.Vulnerabilities
                .AsNoTracking()
                .GroupBy(v => v.Severity ?? "Unknown")
                .Select(g => new { Severity = g.Key, Count = g.Count() })
                .ToListAsync();

            int severe = 0, high = 0, medium = 0, low = 0, info = 0, unknown = 0;
            foreach (var g in severityGroups)
            {
                var s = (g.Severity ?? string.Empty).Trim();
                switch (s.ToLowerInvariant())
                {
                    case "critical":
                    case "severe":
                        severe += g.Count;
                        break;
                    case "high":
                        high += g.Count;
                        break;
                    case "medium":
                        medium += g.Count;
                        break;
                    case "low":
                        low += g.Count;
                        break;
                    case "info":
                    case "information":
                        info += g.Count;
                        break;
                    default:
                        unknown += g.Count;
                        break;
                }
            }

            var tutorials = await _db.Tutorials.AsNoTracking().OrderBy(t => t.Title).ToListAsync();
            var groups = new Dictionary<string, List<Tutorial>>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in tutorials)
            {
                var tag = "Uncategorized";
                if (!string.IsNullOrWhiteSpace(t.RelationalTags))
                {
                    var first = t.RelationalTags.Split(',').Select(s => s.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
                    if (!string.IsNullOrEmpty(first)) tag = first!;
                }

                if (!groups.ContainsKey(tag)) groups[tag] = new List<Tutorial>();
                groups[tag].Add(t);
            }

            return Ok(new
            {
                Vulnerabilities = vulnerabilities,
                Counts = new { Severe = severe, High = high, Medium = medium, Low = low, Info = info, Unknown = unknown, Total = severe + high + medium + low + info + unknown },
                Tutorials = tutorials,
                TutorialGroups = groups
            });
        }

        public class ChatRequest
        {
            public List<string>? History { get; set; }
            public string? Message { get; set; }
        }

        [HttpPost("chat")]
        public async Task<IActionResult> PostChat([FromBody] ChatRequest req)
        {
            var history = req?.History ?? new List<string>();
            if (!string.IsNullOrWhiteSpace(req?.Message))
            {
                history.Add(req.Message.Trim());
            }

            // Rebuild counts/tutorials for immediate response
            var counts = await _db.Vulnerabilities.AsNoTracking()
                .GroupBy(v => v.Severity ?? "Unknown")
                .Select(g => new { Severity = g.Key, Count = g.Count() })
                .ToListAsync();

            var tutorials = await _db.Tutorials.AsNoTracking().OrderBy(t => t.Title).ToListAsync();

            return Ok(new { History = history, Counts = counts, Tutorials = tutorials });
        }

        [HttpPost("clear-chat")]
        public IActionResult ClearChat()
        {
            return Ok(new { History = new List<string>() });
        }
    }
}
