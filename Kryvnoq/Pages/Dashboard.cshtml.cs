using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Kryvnoq.Data;
using Kryvnoq.Models;

namespace Kryvnoq.Pages
{
    public class DashboardModel : PageModel
    {
        private readonly AppDbContext _db;

        public DashboardModel(AppDbContext db)
        {
            _db = db;
        }

        public List<Vulnerability> Vulnerabilities { get; set; } = new List<Vulnerability>();
        public int SevereCount { get; set; }
        public int HighCount { get; set; }
        public int MediumCount { get; set; }
        public int LowCount { get; set; }
        public int InfoCount { get; set; }
        public int UnknownCount { get; set; }
        public int TotalCount { get; set; }
        // Chat support (stored in TempData as JSON)
        [BindProperty]
        public string? ChatInput { get; set; }

        [TempData]
        public string? ChatHistoryJson { get; set; }

        public List<string> ChatMessages { get; set; } = new List<string>();
        public List<Tutorial> Tutorials { get; set; } = new List<Tutorial>();
        // Grouped by category (first tag or 'Uncategorized')
        public Dictionary<string, List<Tutorial>> TutorialGroups { get; set; } = new Dictionary<string, List<Tutorial>>();

        public async Task OnGetAsync()
        {
            // Load latest vulnerabilities; limit to 200 for performance
            Vulnerabilities = await _db.Vulnerabilities
                .AsNoTracking()
                .OrderByDescending(v => v.ID)
                .Take(200)
                .ToListAsync();

            // Compute overall severity counts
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

            SevereCount = severe;
            HighCount = high;
            MediumCount = medium;
            LowCount = low;
            InfoCount = info;
            UnknownCount = unknown;
            TotalCount = severe + high + medium + low + info + unknown;

            // Load tutorials and group them by first relational tag
            Tutorials = await _db.Tutorials.AsNoTracking().OrderBy(t => t.Title).ToListAsync();
            var groups = new Dictionary<string, List<Tutorial>>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in Tutorials)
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

            TutorialGroups = groups;
        }
        public async Task<IActionResult> OnPostSendChat()
        {
            // Load existing chat history from TempData (if any)
            if (!string.IsNullOrEmpty(ChatHistoryJson))
            {
                try
                {
                    ChatMessages = JsonSerializer.Deserialize<List<string>>(ChatHistoryJson) ?? new List<string>();
                }
                catch
                {
                    ChatMessages = new List<string>();
                }
            }

            // Append new message if provided
            if (!string.IsNullOrWhiteSpace(ChatInput))
            {
                ChatMessages.Add(ChatInput.Trim());
            }

            // Persist chat history and clear input for subsequent render
            ChatHistoryJson = JsonSerializer.Serialize(ChatMessages);
            ChatInput = string.Empty;

            // Rebuild page model so computed data is present for the immediate render
            await OnGetAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostClearChat()
        {
            ChatMessages = new List<string>();
            ChatHistoryJson = JsonSerializer.Serialize(ChatMessages);
            ChatInput = string.Empty;
            await OnGetAsync();
            return Page();
        }
    }
}
