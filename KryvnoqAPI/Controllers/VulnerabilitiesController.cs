using KryvnoqAPI.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KryvnoqAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class VulnerabilitiesController : ControllerBase
{
    private readonly AppDbContext _db;

    public VulnerabilitiesController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPut("{id:int}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] StatusUpdateRequest request)
    {
        var status = request.Status?.Trim();
        if (status is not ("Active" or "Resolved"))
            return BadRequest(new { error = "Status must be Active or Resolved." });

        var vulnerability = await _db.Vulnerabilities.FirstOrDefaultAsync(v => v.ID == id);
        if (vulnerability is null)
            return NotFound(new { error = "Vulnerability not found." });

        vulnerability.Status = status;
        await _db.SaveChangesAsync();
        return Ok(new { vulnerability.ID, vulnerability.Status });
    }

    public sealed class StatusUpdateRequest
    {
        public string? Status { get; set; }
    }
}
