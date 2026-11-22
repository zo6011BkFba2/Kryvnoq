using System.Text.Json;
using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Controllers;
using KryvnoqAPI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kryvnoq.Tests;

public sealed class ControllerTests
{
    [Fact]
    public async Task DashboardCountsActiveSeveritiesAndHonorsStatusSeverityAndSortFilters()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Vulnerabilities.AddRange(
            Finding("host-z", "High", "Active", "101", "CVE-2024-1001"),
            Finding("host-a", "High", "Active", "102", "CVE-2024-1002"),
            Finding("host-m", "Severe", "Active", "103", "CVE-2024-1003"),
            Finding("host-old", "Low", "Remediated", "104", "CVE-2024-1004"));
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
    public async Task DashboardSupportsCveAndPluginIdentifierSorts()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Vulnerabilities.AddRange(
            Finding("host-1", "High", "Active", "20", "CVE-2024-2000"),
            Finding("host-2", "High", "Active", "10", "CVE-2024-1000"));
        await database.Context.SaveChangesAsync();
        var controller = new DashboardController(database.Context, null!);

        var cveResult = Assert.IsType<OkObjectResult>(await controller.GetSummary(status: "All", sort: "cve-asc"));
        var cveItems = JsonSerializer.SerializeToElement(cveResult.Value).GetProperty("Vulnerabilities").EnumerateArray().ToArray();
        Assert.Equal(new[] { "CVE-2024-1000", "CVE-2024-2000" }, cveItems.Select(item => item.GetProperty("CVE").GetString()).ToArray());

        var pluginResult = Assert.IsType<OkObjectResult>(await controller.GetSummary(status: "All", sort: "plugin-desc"));
        var pluginItems = JsonSerializer.SerializeToElement(pluginResult.Value).GetProperty("Vulnerabilities").EnumerateArray().ToArray();
        Assert.Equal(new[] { "20", "10" }, pluginItems.Select(item => item.GetProperty("PluginId").GetString()).ToArray());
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
    public async Task DashboardAggregatesByPluginBeforePaginationAndUsesNumericSeverityRanks()
    {
        using var database = new SqliteTestDatabase();
        database.Context.Vulnerabilities.AddRange(
            Finding("web-01", "High", "Active", "500", "CVE-2025-5000"),
            Finding("web-02", "Critical", "Remediated", "500", "CVE-2025-5000"),
            Finding("web-03", "High", "Active", "500", "CVE-2025-5000"),
            Finding("db-01", "Medium", "Active", "600", "CVE-2025-6000"));
        var host02 = database.Context.Vulnerabilities.Local.Single(item => item.Host == "web-02");
        host02.Evidence = "patched package verified";
        await database.Context.SaveChangesAsync();
        var controller = new DashboardController(database.Context, null!);

        var response = Assert.IsType<OkObjectResult>(await controller.GetSummary(
            page: 1, pageSize: 1, status: "All", sort: "severity-desc"));
        var document = JsonSerializer.SerializeToElement(response.Value);
        var finding = Assert.Single(document.GetProperty("Vulnerabilities").EnumerateArray());
        var hosts = finding.GetProperty("Hosts").EnumerateArray().ToArray();

        Assert.Equal(2, document.GetProperty("FilteredCount").GetInt32());
        Assert.Equal(1, document.GetProperty("Page").GetInt32());
        Assert.Equal(1, document.GetProperty("PageSize").GetInt32());
        Assert.Equal(3, finding.GetProperty("AffectedHostCount").GetInt32());
        Assert.Equal(2, finding.GetProperty("ActiveHostCount").GetInt32());
        Assert.Equal(1, finding.GetProperty("RemediatedHostCount").GetInt32());
        Assert.Equal("Partially Remediated (1/3)", finding.GetProperty("AggregateStatus").GetString());
        Assert.Equal(new[] { "web-01", "web-02", "web-03" }, hosts.Select(host => host.GetProperty("Host").GetString()).ToArray());
        Assert.Equal("patched package verified", hosts[1].GetProperty("Evidence").GetString());
    }

    [Fact]
    public async Task BulkDispositionUpdateChangesAllRequestedHostsAtomically()
    {
        using var database = new SqliteTestDatabase();
        var first = Finding("web-01", "High", "Active", "500", "CVE-2025-5000");
        var second = Finding("web-02", "High", "Active", "500", "CVE-2025-5000");
        database.Context.Vulnerabilities.AddRange(first, second);
        await database.Context.SaveChangesAsync();
        var controller = new VulnerabilitiesController(database.Context);

        var response = await controller.UpdateStatuses(new VulnerabilitiesController.BulkStatusUpdateRequest
        {
            VulnerabilityIds = [first.ID, second.ID],
            Status = "Remediated",
            TriageNote = "Verified by the owner and rescan."
        }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(response);
        Assert.All(await database.Context.Vulnerabilities.ToListAsync(), finding =>
        {
            Assert.Equal("Remediated", finding.Status);
            Assert.Equal("Verified by the owner and rescan.", finding.TriageNote);
        });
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

    [Fact]
    public async Task DeleteAllTrainingModulesRemovesPracticeAndReferenceGuidesAtomically()
    {
        using var database = new SqliteTestDatabase();
        var tutorial = new Tutorial { Title = "Reference guide" };
        database.Context.Tutorials.Add(tutorial);
        database.Context.Exercises.AddRange(
            new Exercise { Id = "practice-1", Title = "Practice one", Tutorial = tutorial },
            new Exercise { Id = "practice-2", Title = "Practice two" });
        await database.Context.SaveChangesAsync();

        var controller = new TutorialsController(database.Context);
        var response = Assert.IsType<OkObjectResult>(await controller.DeleteAllTrainingModules(CancellationToken.None));
        var result = JsonSerializer.SerializeToElement(response.Value);

        Assert.Equal(2, result.GetProperty("DeletedExercises").GetInt32());
        Assert.Equal(1, result.GetProperty("DeletedTutorials").GetInt32());
        Assert.Empty(await database.Context.Exercises.ToListAsync());
        Assert.Empty(await database.Context.Tutorials.ToListAsync());
    }

    private static Vulnerability Finding(
        string host,
        string severity,
        string status,
        string pluginId = "100",
        string cve = "CVE-2024-1111")
    {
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
