using System.Text;
using System.Xml;
using Kryvnoq.Tests.Infrastructure;
using KryvnoqAPI.Models;
using KryvnoqAPI.Services;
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

    private static NessusParserService CreateParser(SqliteTestDatabase database) =>
        new(database.Context, NullLogger<NessusParserService>.Instance);

    private static MemoryStream ToStream(string content) => new(Encoding.UTF8.GetBytes(content));
}
