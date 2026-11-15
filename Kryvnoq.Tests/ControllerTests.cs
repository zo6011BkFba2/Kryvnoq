using System.Text.Json;
using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Models;
using Microsoft.AspNetCore.Mvc;

namespace Kryvnoq.Tests;

public sealed class ControllerTests
{
    [Fact]
    public async Task DashboardCountsActiveSeveritiesAndHonorsStatusSeverityAndSortFilters()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Vulnerabilities.AddRange(
            Finding("host-z", "High", "Active"),
            Finding("host-a", "High", "Active"),
            Finding("host-m", "Severe", "Active"),
            Finding("host-old", "Low", "Remediated"));
        await database.Context.SaveChangesAsync();
        var controller = new DashboardController(database.Context, null!);

        var summary = Assert.IsType<OkObjectResult>(await controller.GetSummary(
            status: "All", severity: "High", sort: "host-asc"));
        var document = JsonSerializer.SerializeToElement(summary.Value);
        var counts = document.GetProperty("Counts");
        var findings = document.GetProperty("Vulnerabilities").EnumerateArray().ToArray();

        Assert.Equal(1, counts.GetProperty("Severe").GetInt32());
        Assert.Equal(2, counts.GetProperty("High").GetInt32());
        Assert.Equal(3, counts.GetProperty("Total").GetInt32());
        Assert.Equal(2, document.GetProperty("FilteredCount").GetInt32());
        Assert.Equal(new[] { "host-a", "host-z" }, findings.Select(item => item.GetProperty("Host").GetString()).ToArray());
    }

    [Fact]
    public async Task VulnerabilityDispositionUpdateCanonicalizesStatusAndSavesTriageNote()
    {
        using var database = new SqliteTestDatabase();
        var finding = Finding("host-1", "High", "Active");
        database.Context.Vulnerabilities.Add(finding);
        await database.Context.SaveChangesAsync();
        var controller = new VulnerabilitiesController(database.Context);

        var response = await controller.UpdateStatus(finding.ID,
            new VulnerabilitiesController.StatusUpdateRequest
            {
                Status = "false positive",
                TriageNote = "Validated in the approved environment."
            });

        Assert.IsType<OkObjectResult>(response);
        var saved = await database.Context.Vulnerabilities.FindAsync(finding.ID);
        Assert.Equal("False Positive", saved!.Status);
        Assert.Equal("Validated in the approved environment.", saved.TriageNote);
    }

    [Fact]
    public async Task VulnerabilityDispositionUpdateRejectsUnsupportedStatuses()
    {
        using var database = new SqliteTestDatabase();
        var controller = new VulnerabilitiesController(database.Context);

        var response = await controller.UpdateStatus(1,
            new VulnerabilitiesController.StatusUpdateRequest { Status = "Closed" });

        Assert.IsType<BadRequestObjectResult>(response);
    }

    private static Vulnerability Finding(string host, string severity, string status)
    {
        const string pluginId = "100";
        const string cve = "CVE-2024-1111";
        return new Vulnerability
        {
            Host = host,
            PluginId = pluginId,
            CVE = cve,
            Severity = severity,
            Status = status,
            DeduplicationKey = Vulnerability.CreateDeduplicationKey(host, pluginId, cve)
        };
    }
}
