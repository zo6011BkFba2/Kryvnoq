using KryvnoqAPI.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Controllers;

// Enforce a single disposition vocabulary and note limit at the API boundary, regardless of which client submits updates.
[ApiController]
[Route("api/[controller]")]
public sealed class VulnerabilitiesController : ControllerBase
{
    private readonly AppDbContext _db;

    public VulnerabilitiesController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPut("bulk-status")]
    public async Task<IActionResult> UpdateStatuses(
        [FromBody] BulkStatusUpdateRequest request,
        CancellationToken cancellationToken)
    {
        var error = ValidateStatus(request.Status, request.TriageNote);
        if (error is not null)
            return BadRequest(new { error });
        var ids = request.VulnerabilityIds?.Where(id => id > 0).Distinct().ToList() ?? [];
        if (ids.Count is 0 or > 1000)
            return BadRequest(new { error = "Provide between 1 and 1000 vulnerability IDs." });

        var status = CanonicalStatus(request.Status!);
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var vulnerabilities = await _db.Vulnerabilities
            .Where(item => ids.Contains(item.ID))
            .ToListAsync(cancellationToken);
        if (vulnerabilities.Count != ids.Count)
            return NotFound(new { error = "One or more vulnerabilities were not found; no triage changes were saved." });

        foreach (var vulnerability in vulnerabilities)
        {
            vulnerability.Status = status;
            vulnerability.TriageNote = string.IsNullOrWhiteSpace(request.TriageNote) ? null : request.TriageNote.Trim();
        }
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { Updated = vulnerabilities.Count, Status = status });
    }

    // Canonicalize casing before saving so dashboard filters and exports see one stable set of disposition values.
    [HttpPut("{id:int}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] StatusUpdateRequest request)
    {
        var error = ValidateStatus(request.Status, request.TriageNote);
        if (error is not null)
            return BadRequest(new { error });
        var status = CanonicalStatus(request.Status!);

        var vulnerability = await _db.Vulnerabilities.FirstOrDefaultAsync(v => v.ID == id);
        if (vulnerability is null)
            return NotFound(new { error = "Vulnerability not found." });

        vulnerability.Status = status;
        vulnerability.TriageNote = string.IsNullOrWhiteSpace(request.TriageNote) ? null : request.TriageNote.Trim();
        await _db.SaveChangesAsync();
        return Ok(new { vulnerability.ID, vulnerability.Status, vulnerability.TriageNote });
    }

    // Triage notes explain the analyst's decision; they are not vendor remediation and remain attached to the finding.
    public class StatusUpdateRequest
    {
        public string? Status { get; set; }
        public string? TriageNote { get; set; }
    }

    public sealed class BulkStatusUpdateRequest : StatusUpdateRequest
    {
        public List<int>? VulnerabilityIds { get; set; }
    }

    private static string? ValidateStatus(string? value, string? note)
    {
        var supportedStatuses = new[] { "Active", "Remediated", "False Positive", "Accepted Risk", "Resolved" };
        if (value is null || !supportedStatuses.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
            return "Status must be Active, Remediated, False Positive, Accepted Risk, or legacy Resolved.";
        return note?.Length > 4000 ? "Triage note must be 4000 characters or fewer." : null;
    }

    private static string CanonicalStatus(string value) =>
        new[] { "Active", "Remediated", "False Positive", "Accepted Risk", "Resolved" }
            .First(status => string.Equals(status, value.Trim(), StringComparison.OrdinalIgnoreCase));
}
