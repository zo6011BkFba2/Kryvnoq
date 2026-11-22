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
            [FromQuery] string sort = "severity-desc")
        {
            page = Math.Max(page, 1);
            pageSize = Math.Clamp(pageSize, 1, 100);
            if (!new[] { "Active", "Remediated", "False Positive", "Accepted Risk", "Resolved", "All" }
                    .Contains(status, StringComparer.OrdinalIgnoreCase))
                return BadRequest(new { error = "Unsupported disposition filter." });

            var rawFindings = await _db.Vulnerabilities.AsNoTracking().ToListAsync();
            var groups = rawFindings
                .GroupBy(GetSignature, StringComparer.OrdinalIgnoreCase)
                .Select(Aggregate)
                .ToList();

            var activeGroups = groups.Where(item => item.ActiveHostCount > 0).ToList();
            int severe = 0, high = 0, medium = 0, low = 0, info = 0, unknown = 0;
            foreach (var finding in activeGroups)
            {
                switch (SeverityRank(finding.HighestSeverity))
                {
                    case 4: severe++; break;
                    case 3: high++; break;
                    case 2: medium++; break;
                    case 1: low++; break;
                    case 0: info++; break;
                    default: unknown++; break;
                }
            }

            IEnumerable<AggregatedFinding> filtered = groups;
            filtered = status.ToLowerInvariant() switch
            {
                "active" => filtered.Where(item => item.ActiveHostCount > 0),
                "remediated" or "resolved" => filtered.Where(item => item.RemediatedHostCount == item.AffectedHostCount),
                "false positive" => filtered.Where(item => item.Hosts.Any(host => host.Status == "False Positive")),
                "accepted risk" => filtered.Where(item => item.Hosts.Any(host => host.Status == "Accepted Risk")),
                _ => filtered
            };

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                filtered = filtered.Where(item =>
                    Contains(item.CVE, term) || Contains(item.PluginId, term) || Contains(item.PluginName, term) ||
                    Contains(item.Description, term) || Contains(item.Remediation, term) ||
                    item.Hosts.Any(host => Contains(host.Host, term) || Contains(host.Evidence, term) || Contains(host.TriageNote, term)));
            }

            if (!string.IsNullOrWhiteSpace(severity) && !string.Equals(severity, "All", StringComparison.OrdinalIgnoreCase))
            {
                var requestedSeverity = severity.Trim();
                filtered = string.Equals(requestedSeverity, "Severe", StringComparison.OrdinalIgnoreCase)
                    ? filtered.Where(item => SeverityRank(item.HighestSeverity) == 4)
                    : filtered.Where(item => string.Equals(item.HighestSeverity, requestedSeverity, StringComparison.OrdinalIgnoreCase));
            }

            var filteredItems = filtered.ToList();
            var ordered = sort.ToLowerInvariant() switch
            {
                "id-asc" => filteredItems.OrderBy(item => item.RepresentativeId),
                "id-desc" => filteredItems.OrderByDescending(item => item.RepresentativeId),
                "title" or "title-asc" => filteredItems.OrderBy(item => item.PluginName ?? item.CVE),
                "title-desc" => filteredItems.OrderByDescending(item => item.PluginName ?? item.CVE),
                "severity-asc" => filteredItems.OrderBy(item => SeverityRank(item.HighestSeverity)),
                "severity-desc" => filteredItems.OrderByDescending(item => SeverityRank(item.HighestSeverity)),
                "cve" or "cve-asc" => filteredItems.OrderBy(item => item.CVE),
                "cve-desc" => filteredItems.OrderByDescending(item => item.CVE),
                "plugin" or "plugin-asc" => filteredItems.OrderBy(item => item.PluginId),
                "plugin-desc" => filteredItems.OrderByDescending(item => item.PluginId),
                "status" or "status-asc" => filteredItems.OrderBy(item => item.AggregateStatus),
                "status-desc" => filteredItems.OrderByDescending(item => item.AggregateStatus),
                "hosts-asc" => filteredItems.OrderBy(item => item.AffectedHostCount),
                "hosts-desc" => filteredItems.OrderByDescending(item => item.AffectedHostCount),
                "host-asc" => filteredItems.OrderBy(item => item.Host),
                "host-desc" => filteredItems.OrderByDescending(item => item.Host),
                "newest" => filteredItems.OrderByDescending(item => item.RepresentativeId),
                _ => null
            };
            if (ordered is null)
                return BadRequest(new { error = "Unsupported sort order." });

            var filteredCount = filteredItems.Count;
            var vulnerabilities = ordered
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return Ok(new
            {
                Vulnerabilities = vulnerabilities,
                Counts = new { Severe = severe, High = high, Medium = medium, Low = low, Info = info, Unknown = unknown, Total = severe + high + medium + low + info + unknown },
                Page = page,
                PageSize = pageSize,
                FilteredCount = filteredCount
            });
        }

        private static AggregatedFinding Aggregate(IGrouping<string, Vulnerability> group)
        {
            var hosts = group
                .GroupBy(item => item.Host?.Trim() ?? "Unknown host", StringComparer.OrdinalIgnoreCase)
                .Select(hostGroup =>
                {
                    var records = hostGroup.ToList();
                    var representative = records.OrderByDescending(item => SeverityRank(item.Severity)).First();
                    return new FindingHost(representative.ID, representative.Host ?? "Unknown host", representative.Severity ?? "Unknown",
                        EffectiveStatus(representative.Status), JoinEvidence(records.Select(item => item.Evidence)),
                        records.Select(item => item.TriageNote).FirstOrDefault(note => !string.IsNullOrWhiteSpace(note)));
                })
                .OrderBy(item => item.Host, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var source = group.OrderByDescending(item => SeverityRank(item.Severity)).ThenBy(item => item.ID).First();
            var activeCount = hosts.Count(host => IsActive(host.Status));
            var remediatedCount = hosts.Count(host => IsRemediated(host.Status));
            var aggregateStatus = activeCount > 0 && remediatedCount > 0
                ? $"Partially Remediated ({remediatedCount}/{hosts.Count})"
                : activeCount > 0 ? "Active"
                : remediatedCount == hosts.Count ? "Remediated"
                : hosts.All(host => host.Status == "Accepted Risk") ? "Accepted Risk"
                : hosts.All(host => host.Status == "False Positive") ? "False Positive"
                : "In Review";

            return new AggregatedFinding(source.ID, source.ID, source.PluginId, source.PluginName, source.CVE,
                hosts.MaxBy(host => SeverityRank(host.Severity))?.Severity ?? "Unknown", source.Description, source.Remediation,
                hosts[0].Host, aggregateStatus, hosts.Count, activeCount, remediatedCount, hosts[0].Evidence,
                hosts[0].TriageNote, hosts);
        }

        private static string GetSignature(Vulnerability item)
        {
            if (!string.IsNullOrWhiteSpace(item.PluginId)) return $"plugin:{item.PluginId.Trim()}";
            if (!string.IsNullOrWhiteSpace(item.CVE)) return $"cve:{item.CVE.Trim()}";
            return $"name:{item.PluginName?.Trim() ?? "unidentified"}";
        }

        private static string EffectiveStatus(string? status) =>
            string.IsNullOrWhiteSpace(status) || status == "Open" ? "Active" : status;

        private static bool IsActive(string? status) => status is "Active" or "Open";
        private static bool IsRemediated(string? status) => status is "Remediated" or "Resolved";
        private static int SeverityRank(string? severity) => severity?.Trim().ToLowerInvariant() switch
        {
            "critical" or "severe" => 4,
            "high" => 3,
            "medium" => 2,
            "low" => 1,
            "info" or "information" or "informational" => 0,
            _ => -1
        };

        private static bool Contains(string? value, string term) => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        private static string JoinEvidence(IEnumerable<string?> evidence) => string.Join("\n\n", evidence
            .Where(item => !string.IsNullOrWhiteSpace(item)).Distinct(StringComparer.Ordinal));

        public sealed record FindingHost(int Id, string Host, string Severity, string Status, string? Evidence, string? TriageNote);
        public sealed record AggregatedFinding(
            int Id, int RepresentativeId, string? PluginId, string? PluginName, string? CVE,
            string HighestSeverity, string? Description, string? Remediation, string Host, string AggregateStatus,
            int AffectedHostCount, int ActiveHostCount, int RemediatedHostCount, string? Evidence,
            string? TriageNote, IReadOnlyList<FindingHost> Hosts)
        {
            public string Severity => HighestSeverity;
            public string Status => AggregateStatus;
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
