using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;

namespace KryvnoqAPI.Controllers
{
    // Keep summary queries bounded and serve tutor streaming here so the desktop uses one configured API boundary.
    [ApiController]
    [Route("api/[controller]")]
    public class DashboardController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IOllamaTutorService _tutor;

        public DashboardController(AppDbContext db, IOllamaTutorService tutor)
        {
            _db = db;
            _tutor = tutor;
        }

        // Severity totals intentionally cover active findings while the page itself honors the analyst's chosen status filter.
        [HttpGet("summary")]
        public async Task<IActionResult> GetSummary(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 50,
            [FromQuery] string? search = null,
            [FromQuery] string? severity = null,
            [FromQuery] string status = "Active",
            [FromQuery] string sort = "newest")
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, 100);
            if (!new[] { "Active", "Remediated", "False Positive", "Accepted Risk", "Resolved", "All" }
                    .Contains(status, StringComparer.OrdinalIgnoreCase))
                return BadRequest(new { error = "Unsupported disposition filter." });

            var activeVulnerabilities = _db.Vulnerabilities.AsNoTracking()
                .Where(v => v.Status == null || v.Status == "Open" || v.Status == "Active");
            var severityGroups = await activeVulnerabilities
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

            var query = _db.Vulnerabilities.AsNoTracking();
            query = status.ToLowerInvariant() switch
            {
                "active" => query.Where(v => v.Status == null || v.Status == "Open" || v.Status == "Active"),
                "remediated" => query.Where(v => v.Status == "Remediated"),
                "false positive" => query.Where(v => v.Status == "False Positive"),
                "accepted risk" => query.Where(v => v.Status == "Accepted Risk"),
                "resolved" => query.Where(v => v.Status == "Resolved"),
                _ => query
            };

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                query = query.Where(v => (v.CVE ?? "").Contains(term) ||
                                         (v.PluginId ?? "").Contains(term) ||
                                         (v.PluginName ?? "").Contains(term) ||
                                         (v.Host ?? "").Contains(term) ||
                                         (v.Description ?? "").Contains(term) ||
                                         (v.Evidence ?? "").Contains(term) ||
                                         (v.Remediation ?? "").Contains(term) ||
                                         (v.TriageNote ?? "").Contains(term));
            }

            if (!string.IsNullOrWhiteSpace(severity) && !string.Equals(severity, "All", StringComparison.OrdinalIgnoreCase))
            {
                var requestedSeverity = severity.Trim();
                if (string.Equals(requestedSeverity, "Severe", StringComparison.OrdinalIgnoreCase))
                    query = query.Where(v => v.Severity == "Severe" || v.Severity == "Critical");
                else
                    query = query.Where(v => v.Severity == requestedSeverity);
            }

            var filteredCount = await query.CountAsync();
            var orderedQuery = sort.ToLowerInvariant() switch
            {
                "id-asc" => query.OrderBy(v => v.ID),
                "id-desc" => query.OrderByDescending(v => v.ID),
                "title-asc" => query.OrderBy(v => v.PluginName ?? v.CVE),
                "title-desc" => query.OrderByDescending(v => v.PluginName ?? v.CVE),
                "severity-asc" => query.OrderBy(v => v.Severity),
                "severity-desc" => query.OrderByDescending(v => v.Severity),
                "cve-asc" => query.OrderBy(v => v.CVE),
                "cve-desc" => query.OrderByDescending(v => v.CVE),
                "plugin-asc" => query.OrderBy(v => v.PluginId),
                "plugin-desc" => query.OrderByDescending(v => v.PluginId),
                "status-asc" => query.OrderBy(v => v.Status),
                "status-desc" => query.OrderByDescending(v => v.Status),
                "host-asc" => query.OrderBy(v => v.Host),
                "host-desc" => query.OrderByDescending(v => v.Host),
                "newest" => query.OrderByDescending(v => v.ID),
                _ => null
            };
            if (orderedQuery is null)
                return BadRequest(new { error = "Unsupported sort order." });

            var vulnerabilities = await orderedQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return Ok(new
            {
                Vulnerabilities = vulnerabilities,
                Counts = new { Severe = severe, High = high, Medium = medium, Low = low, Info = info, Unknown = unknown, Total = severe + high + medium + low + info + unknown },
                Page = page,
                PageSize = pageSize,
                FilteredCount = filteredCount
            });
        }

        // Resolve context by database ID on the server; the client cannot substitute arbitrary finding fields into tutor policy.
        [HttpPost("chat")]
        public async Task StreamChat([FromBody] ChatPromptRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.Message))
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            Vulnerability? vulnerability = null;
            if (request.VulnerabilityId is int vulnerabilityId)
            {
                vulnerability = await _db.Vulnerabilities.AsNoTracking()
                    .FirstOrDefaultAsync(v => v.ID == vulnerabilityId, cancellationToken);
                if (vulnerability is null)
                {
                    Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
            }

            Response.ContentType = "text/event-stream";
            try
            {
                await foreach (var token in _tutor.StreamResponseAsync(
                    request.Message.Trim(), request.History, vulnerability, cancellationToken))
                {
                    await Response.WriteAsync($"data: {JsonSerializer.Serialize(token)}\n\n", cancellationToken);
                    await Response.Body.FlushAsync(cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                await Response.WriteAsync(
                    $"event: error\ndata: {JsonSerializer.Serialize("The local tutor is unavailable. Start Ollama and verify the configured Gemma 4 model.")}\n\n",
                    CancellationToken.None);
                await Response.Body.FlushAsync(CancellationToken.None);
            }

        }

        // Chat history is client-owned; this endpoint preserves the existing contract without server-side transcript storage.
        [HttpPost("clear-chat")]
        public IActionResult ClearChat()
        {
            return Ok(new { History = new List<string>() });
        }
    }
}
