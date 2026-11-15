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

    // Canonicalize casing before saving so dashboard filters and exports see one stable set of disposition values.
    [HttpPut("{id:int}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] StatusUpdateRequest request)
    {
        var status = request.Status?.Trim();
        var supportedStatuses = new[] { "Active", "Remediated", "False Positive", "Accepted Risk", "Resolved" };
        if (status is null || !supportedStatuses.Contains(status, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { error = "Status must be Active, Remediated, False Positive, Accepted Risk, or legacy Resolved." });
        if (request.TriageNote?.Length > 4000)
            return BadRequest(new { error = "Triage note must be 4000 characters or fewer." });

        status = supportedStatuses.First(value => string.Equals(value, status, StringComparison.OrdinalIgnoreCase));

        var vulnerability = await _db.Vulnerabilities.FirstOrDefaultAsync(v => v.ID == id);
        if (vulnerability is null)
            return NotFound(new { error = "Vulnerability not found." });

        vulnerability.Status = status;
        vulnerability.TriageNote = string.IsNullOrWhiteSpace(request.TriageNote) ? null : request.TriageNote.Trim();
        await _db.SaveChangesAsync();
        return Ok(new { vulnerability.ID, vulnerability.Status, vulnerability.TriageNote });
    }

    // Triage notes explain the analyst's decision; they are not vendor remediation and remain attached to the finding.
    public sealed class StatusUpdateRequest
    {
        public string? Status { get; set; }
        public string? TriageNote { get; set; }
    }
}
