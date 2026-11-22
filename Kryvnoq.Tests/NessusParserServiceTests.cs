using System.Text;
using System.Xml;
using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kryvnoq.Tests;

public sealed class NessusParserServiceTests
{
    [Fact]
    public async Task XmlImportKeepsEvidenceAndVendorRemediationSeparate()
    {
        using var database = new SqliteTestDatabase();
        var parser = CreateParser(database);
        var xml = """
            <NessusClientData_v2><Report><ReportHost name="host-1"><ReportItem pluginID="19506" pluginName="Service Detection" severity="3"><cve>CVE-2024-1234</cve><description>Service is exposed.</description><solution>Restrict access to the service.</solution><plugin_output>Observed service banner.</plugin_output></ReportItem></ReportHost></Report></NessusClientData_v2>
            """;

        var result = await parser.ParseAndSaveAsync(ToStream(xml), "scan.nessus");
        var finding = Assert.Single(database.Context.Vulnerabilities);

        Assert.Equal(1, result.ImportedRows);
        Assert.Equal("19506", finding.PluginId);
        Assert.Equal("Service Detection", finding.PluginName);
        Assert.Equal("CVE-2024-1234", finding.CVE);
        Assert.Equal("Service is exposed.", finding.Description);
        Assert.Equal("Observed service banner.", finding.Evidence);
        Assert.Equal("Restrict access to the service.", finding.Remediation);
    }

    [Fact]
    public async Task CsvImportLeavesRemediationEmptyWhenSolutionIsMissing()
    {
        using var database = new SqliteTestDatabase();
        var parser = CreateParser(database);
        const string csv = "Host,Plugin ID,Plugin Name,CVE,Risk,Description,Plugin Output\r\n" +
                           "host-2,1234,Example Plugin,CVE-2024-5678,High,Finding details,Observed output";

        var result = await parser.ParseAndSaveAsync(ToStream(csv), "scan.csv");
        var finding = Assert.Single(database.Context.Vulnerabilities);

        Assert.Equal(1, result.ImportedRows);
        Assert.Equal("Finding details", finding.Description);
        Assert.Equal("Observed output", finding.Evidence);
        Assert.Null(finding.Remediation);
    }

    [Fact]
    public async Task DuplicateRowsAreDetectedAcrossParserBatches()
    {
        using var database = new SqliteTestDatabase();
        var parser = CreateParser(database);
        var repeatedItem = "<ReportItem pluginID=\"1234\" pluginName=\"Example\" severity=\"2\"><cve>CVE-2024-5678</cve></ReportItem>";
        var xml = $"<NessusClientData_v2><Report><ReportHost name=\"host-3\">{string.Concat(Enumerable.Repeat(repeatedItem, 201))}</ReportHost></Report></NessusClientData_v2>";

        var result = await parser.ParseAndSaveAsync(ToStream(xml), "scan.nessus");

        Assert.Equal(201, result.ParsedRows);
        Assert.Equal(1, result.ImportedRows);
        Assert.Equal(200, result.DuplicateRows);
        Assert.Single(database.Context.Vulnerabilities);
    }

    [Fact]
    public async Task MalformedXmlRollsBackRowsAlreadyWrittenByEarlierBatches()
    {
        using var database = new SqliteTestDatabase();
        var parser = CreateParser(database);
        var validItems = string.Concat(Enumerable.Range(1, 200).Select(index =>
            $"<ReportItem pluginID=\"{index}\" pluginName=\"Example\" severity=\"2\"><cve>CVE-2024-{index:D4}</cve></ReportItem>"));
        var xml = $"<NessusClientData_v2><Report><ReportHost name=\"host-4\">{validItems}</ReportHost><ReportHost name=\"broken\"><ReportItem pluginID=\"unfinished\"";

        await Assert.ThrowsAsync<XmlException>(() => parser.ParseAndSaveAsync(ToStream(xml), "broken.nessus"));

        Assert.Empty(database.Context.Vulnerabilities);
    }

    [Fact]
    public async Task ReimportRefreshesScannerMetadataAndPreservesAnalystTriageUnlessRemediated()
    {
        using var database = new SqliteTestDatabase();
        var parser = CreateParser(database);
        const string firstScan = """
            <NessusClientData_v2><Report><ReportHost name="web-01"><ReportItem pluginID="500" pluginName="Old name" severity="2"><cve>CVE-2025-5000</cve><description>Old description</description><solution>Old fix</solution><plugin_output>Old evidence</plugin_output></ReportItem></ReportHost></Report></NessusClientData_v2>
            """;
        await parser.ParseAndSaveAsync(ToStream(firstScan), "first.nessus");
        var finding = await database.Context.Vulnerabilities.SingleAsync();
        finding.Status = "Accepted Risk";
        finding.TriageNote = "Risk approved until maintenance window.";
        await database.Context.SaveChangesAsync();
        const string updatedScan = """
            <NessusClientData_v2><Report><ReportHost name="web-01"><ReportItem pluginID="500" pluginName="Updated name" severity="3"><cve>CVE-2025-5000</cve><description>Updated description</description><solution>Updated fix</solution><plugin_output>Updated evidence</plugin_output></ReportItem></ReportHost></Report></NessusClientData_v2>
            """;

        var result = await parser.ParseAndSaveAsync(ToStream(updatedScan), "updated.nessus");

        Assert.Equal(0, result.ImportedRows);
        Assert.Equal(1, result.DuplicateRows);
        Assert.Equal("Updated name", finding.PluginName);
        Assert.Equal("Updated description", finding.Description);
        Assert.Equal("Updated fix", finding.Remediation);
        Assert.Equal("Updated evidence", finding.Evidence);
        Assert.Equal("High", finding.Severity);
        Assert.Equal("Accepted Risk", finding.Status);
        Assert.Equal("Risk approved until maintenance window.", finding.TriageNote);

        const string scanWithoutSolution = """
            <NessusClientData_v2><Report><ReportHost name="web-01"><ReportItem pluginID="500" pluginName="Updated name" severity="3"><cve>CVE-2025-5000</cve><description>Updated description</description><plugin_output>Updated evidence</plugin_output></ReportItem></ReportHost></Report></NessusClientData_v2>
            """;
        await parser.ParseAndSaveAsync(ToStream(scanWithoutSolution), "no-solution.nessus");
        Assert.Null(finding.Remediation);
        Assert.Equal("Accepted Risk", finding.Status);

        finding.Status = "Remediated";
        await database.Context.SaveChangesAsync();
        await parser.ParseAndSaveAsync(ToStream(updatedScan), "redetected.nessus");

        Assert.Equal("Active", finding.Status);
        Assert.Equal("Risk approved until maintenance window.", finding.TriageNote);
    }

    [Fact]
    public async Task MultiPortRowsForOneHostAndPluginMergeTheirEvidence()
    {
        using var database = new SqliteTestDatabase();
        var parser = CreateParser(database);
        const string xml = """
            <NessusClientData_v2><Report><ReportHost name="web-02">
              <ReportItem pluginID="900" pluginName="TLS service" severity="2" port="443" protocol="tcp"><cve>CVE-2025-9000</cve><plugin_output>Port 443: certificate expires soon</plugin_output></ReportItem>
              <ReportItem pluginID="900" pluginName="TLS service" severity="2" port="8443" protocol="tcp"><cve>CVE-2025-9000</cve><plugin_output>Port 8443: legacy protocol enabled</plugin_output></ReportItem>
            </ReportHost></Report></NessusClientData_v2>
            """;

        var result = await parser.ParseAndSaveAsync(ToStream(xml), "multi-port.nessus");
        var finding = Assert.Single(database.Context.Vulnerabilities);

        Assert.Equal(2, result.ParsedRows);
        Assert.Equal(1, result.ImportedRows);
        Assert.Equal(1, result.DuplicateRows);
        Assert.Contains("[port 443/tcp]", finding.Evidence);
        Assert.Contains("[port 8443/tcp]", finding.Evidence);
        Assert.Contains("Port 443: certificate expires soon", finding.Evidence);
        Assert.Contains("Port 8443: legacy protocol enabled", finding.Evidence);
    }

    private static NessusParserService CreateParser(SqliteTestDatabase database) =>
        new(database.Context, NullLogger<NessusParserService>.Instance);

    private static MemoryStream ToStream(string content) => new(Encoding.UTF8.GetBytes(content));
}
