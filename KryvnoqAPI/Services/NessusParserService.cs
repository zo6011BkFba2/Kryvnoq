using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using KryvnoqAPI.Data;
using KryvnoqAPI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace KryvnoqAPI.Services
{
    public class NessusParserService : INessusParser
    {
        private readonly AppDbContext _db;
        private readonly ILogger<NessusParserService> _logger;

        public NessusParserService(AppDbContext db, ILogger<NessusParserService> logger)
        {
            _db = db;
            _logger = logger;
        }

        public bool IsSupportedFile(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            return ext == ".nessus" || ext == ".xml" || ext == ".csv";
        }

        public Task<ScanImportResult> PreviewAsync(Stream fileStream, string fileName) => ParseAsync(fileStream, fileName, persist: false);

        public Task<ScanImportResult> ParseAndSaveAsync(Stream fileStream, string fileName) => ParseAsync(fileStream, fileName, persist: true);

        private async Task<ScanImportResult> ParseAsync(Stream fileStream, string fileName, bool persist)
        {
            if (!IsSupportedFile(fileName)) throw new ArgumentException("Unsupported file type", nameof(fileName));

            return Path.GetExtension(fileName).Equals(".csv", StringComparison.OrdinalIgnoreCase)
                ? await ParseCsvAsync(fileStream, persist)
                : await ParseXmlAsync(fileStream, persist);
        }

        private async Task<ScanImportResult> ParseCsvAsync(Stream fileStream, bool persist)
        {
            using var parser = new TextFieldParser(fileStream, Encoding.UTF8, true)
            {
                TextFieldType = FieldType.Delimited,
                HasFieldsEnclosedInQuotes = true,
                TrimWhiteSpace = true
            };
            parser.SetDelimiters(",");

            var headers = parser.ReadFields();
            if (headers is null || headers.Length == 0)
                throw new InvalidDataException("The CSV file is empty or has no header row.");

            var headerMap = headers
                .Select((header, index) => new { Name = NormalizeHeader(header), Index = index })
                .Where(header => header.Name.Length > 0)
                .ToDictionary(header => header.Name, header => header.Index, StringComparer.OrdinalIgnoreCase);

            if (!HasHeader(headerMap, "host", "hostname", "ipaddress") ||
                !HasHeader(headerMap, "risk", "severity", "riskfactor"))
                throw new InvalidDataException("The CSV must include Host and Risk/Severity columns.");

            var batch = new List<Vulnerability>(200);
            var parsedRows = 0;
            var skippedRows = 0;
            var importedRows = 0;
            var duplicateRows = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (!parser.EndOfData)
            {
                var fields = parser.ReadFields();
                if (fields is null)
                {
                    skippedRows++;
                    continue;
                }

                var host = GetField(fields, headerMap, "host", "hostname", "ipaddress");
                var cve = GetField(fields, headerMap, "cve", "cves");
                var mitigation = GetField(fields, headerMap, "solution", "remediation", "mitigation")
                    ?? GetField(fields, headerMap, "pluginoutput")
                    ?? GetField(fields, headerMap, "synopsis")
                    ?? GetField(fields, headerMap, "description");

                if (string.IsNullOrWhiteSpace(host) ||
                    (string.IsNullOrWhiteSpace(cve) && string.IsNullOrWhiteSpace(mitigation)))
                {
                    skippedRows++;
                    continue;
                }

                parsedRows++;
                batch.Add(new Vulnerability
                {
                    Host = host,
                    CVE = string.IsNullOrWhiteSpace(cve) ? null : cve,
                    Severity = NormalizeSeverity(GetField(fields, headerMap, "risk", "severity", "riskfactor")),
                    Status = "Active",
                    Mitigation = string.IsNullOrWhiteSpace(mitigation) ? null : mitigation
                });

                if (batch.Count >= 200)
                {
                    var batchResult = await SaveBatchAsync(batch, persist, seen);
                    importedRows += batchResult.ImportedRows;
                    duplicateRows += batchResult.DuplicateRows;
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                var batchResult = await SaveBatchAsync(batch, persist, seen);
                importedRows += batchResult.ImportedRows;
                duplicateRows += batchResult.DuplicateRows;
            }

            return new ScanImportResult(parsedRows, importedRows, duplicateRows, skippedRows);
        }

        private async Task<ScanImportResult> ParseXmlAsync(Stream fileStream, bool persist)
        {

            var vulnerabilities = new List<Vulnerability>();
            const int batchSize = 200;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parsedRows = 0;
            var skippedRows = 0;
            var importedRows = 0;
            var duplicateRows = 0;

            try
            {
                var settings = new System.Xml.XmlReaderSettings
                {
                    DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                    XmlResolver = null,
                    IgnoreComments = true,
                    IgnoreWhitespace = true
                };
                using var reader = System.Xml.XmlReader.Create(fileStream, settings);

                while (reader.ReadToFollowing("ReportHost"))
                {
                    using var sub = reader.ReadSubtree();
                    if (!sub.Read())
                    {
                        _logger.LogWarning("Empty ReportHost subtree encountered, skipping.");
                        skippedRows++;
                        continue;
                    }

                    XElement hostElem;
                    try
                    {
                        hostElem = XElement.Load(sub);
                    }
                    catch (System.Xml.XmlException xex)
                    {
                        _logger.LogWarning(xex, "Failed to load ReportHost subtree, skipping.");
                        skippedRows++;
                        continue;
                    }

                    var hostName = hostElem.Attribute("name")?.Value ?? string.Empty;
                    var hostIp = hostElem.Elements()
                        .Where(e => string.Equals(e.Name.LocalName, "HostProperties", StringComparison.OrdinalIgnoreCase))
                        .SelectMany(e => e.Elements())
                        .FirstOrDefault(e => string.Equals(e.Name.LocalName, "tag", StringComparison.OrdinalIgnoreCase) &&
                                             string.Equals((string?)e.Attribute("name"), "host-ip", StringComparison.OrdinalIgnoreCase))
                        ?.Value.Trim();
                    var host = string.IsNullOrWhiteSpace(hostIp) ? hostName : hostIp;

                    var reportItems = hostElem.Elements().Where(e => string.Equals(e.Name.LocalName, "ReportItem", StringComparison.OrdinalIgnoreCase));
                    foreach (var item in reportItems)
                    {
                        try
                        {
                            string? cve = null;
                            var cveValues = item.Descendants()
                                .Where(d => string.Equals(d.Name.LocalName, "cve", StringComparison.OrdinalIgnoreCase))
                                .Select(x => x.Value?.Trim())
                                .Where(s => !string.IsNullOrWhiteSpace(s))
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToList();
                            if (cveValues.Count > 0)
                                cve = string.Join(";", cveValues);

                            var pluginId = (string?)item.Attribute("pluginID") ?? (string?)item.Attribute("pluginId");
                            var pluginName = (string?)item.Attribute("pluginName") ?? (string?)item.Attribute("pluginname");
                            var title = string.IsNullOrWhiteSpace(pluginName)
                                ? $"Nessus plugin {pluginId ?? "unknown"}"
                                : pluginName.Trim();
                            var identity = string.IsNullOrWhiteSpace(cve)
                                ? $"{title} (plugin {pluginId ?? "unknown"})"
                                : cve;

                            string severity = "Unknown";
                            var sevAttr = item.Attribute("severity")?.Value;
                            if (!string.IsNullOrEmpty(sevAttr) && int.TryParse(sevAttr, out var sevInt))
                            {
                                severity = sevInt switch
                                {
                                    0 => "Info",
                                    1 => "Low",
                                    2 => "Medium",
                                    3 => "High",
                                    4 => "Severe",
                                    _ => "Unknown"
                                };
                            }
                            else
                            {
                                var riskFactor = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "risk_factor", StringComparison.OrdinalIgnoreCase));
                                var sevElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "severity", StringComparison.OrdinalIgnoreCase));
                                severity = NormalizeSeverity(riskFactor?.Value ?? sevElem?.Value);
                            }

                            var status = "Active";

                            string? mitigation = null;
                            var solutionElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "solution", StringComparison.OrdinalIgnoreCase));
                            if (solutionElem != null && !IsUnavailableValue(solutionElem.Value))
                                mitigation = solutionElem.Value.Trim();
                            if (string.IsNullOrWhiteSpace(mitigation))
                            {
                                var syn = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "synopsis", StringComparison.OrdinalIgnoreCase));
                                if (syn != null && !IsUnavailableValue(syn.Value))
                                    mitigation = syn.Value.Trim();
                            }

                            if (string.IsNullOrWhiteSpace(mitigation))
                            {
                                var pluginOutput = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "plugin_output", StringComparison.OrdinalIgnoreCase));
                                if (pluginOutput != null && !IsUnavailableValue(pluginOutput.Value))
                                    mitigation = pluginOutput.Value.Trim();
                            }

                            if (string.IsNullOrWhiteSpace(mitigation))
                            {
                                var description = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "description", StringComparison.OrdinalIgnoreCase));
                                if (description != null && !IsUnavailableValue(description.Value))
                                    mitigation = description.Value.Trim();
                            }

                            var vuln = new Vulnerability
                            {
                                CVE = identity,
                                Host = string.IsNullOrWhiteSpace(host) ? null : host,
                                Severity = severity,
                                Status = status,
                                Mitigation = mitigation
                            };

                            if (string.IsNullOrWhiteSpace(vuln.Host))
                            {
                                skippedRows++;
                                continue;
                            }

                            parsedRows++;
                            vulnerabilities.Add(vuln);

                            if (vulnerabilities.Count >= batchSize)
                            {
                                var batchResult = await SaveBatchAsync(vulnerabilities, persist, seen);
                                importedRows += batchResult.ImportedRows;
                                duplicateRows += batchResult.DuplicateRows;
                                vulnerabilities.Clear();
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Skipping a ReportItem due to parse error");
                            skippedRows++;
                        }
                    }
                }

                if (vulnerabilities.Count > 0)
                {
                    var batchResult = await SaveBatchAsync(vulnerabilities, persist, seen);
                    importedRows += batchResult.ImportedRows;
                    duplicateRows += batchResult.DuplicateRows;
                }

                return new ScanImportResult(parsedRows, importedRows, duplicateRows, skippedRows);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse and save Nessus file");
                throw;
            }
        }

        private async Task<(int ImportedRows, int DuplicateRows)> SaveBatchAsync(
            IReadOnlyCollection<Vulnerability> vulnerabilities,
            bool persist,
            HashSet<string> seen)
        {
            var hosts = vulnerabilities.Select(v => v.Host ?? string.Empty).Distinct().ToList();
            var existing = await _db.Vulnerabilities.AsNoTracking()
                .Where(v => hosts.Contains(v.Host ?? string.Empty))
                .ToListAsync();
            var existingKeys = new HashSet<string>(
                existing.Select(v => $"{v.Host}||{v.CVE}||{v.Mitigation}"),
                StringComparer.OrdinalIgnoreCase);
            var toAdd = new List<Vulnerability>();
            var duplicateRows = 0;
            foreach (var vulnerability in vulnerabilities)
            {
                var key = $"{vulnerability.Host}||{vulnerability.CVE}||{vulnerability.Mitigation}";
                if (existingKeys.Contains(key) || !seen.Add(key))
                {
                    duplicateRows++;
                    continue;
                }

                toAdd.Add(vulnerability);
            }

            if (persist && toAdd.Count > 0)
            {
                await _db.Vulnerabilities.AddRangeAsync(toAdd);
                await _db.SaveChangesAsync();
            }

            return (toAdd.Count, duplicateRows);
        }

        private static bool HasHeader(IReadOnlyDictionary<string, int> headers, params string[] aliases) =>
            aliases.Any(headers.ContainsKey);

        private static string? GetField(string[] fields, IReadOnlyDictionary<string, int> headers, params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                if (headers.TryGetValue(alias, out var index) && index < fields.Length)
                    return string.IsNullOrWhiteSpace(fields[index]) ? null : fields[index].Trim();
            }

            return null;
        }

        private static string NormalizeHeader(string? header) =>
            new string((header ?? string.Empty).Trim().TrimStart('\uFEFF').ToLowerInvariant()
                .Where(char.IsLetterOrDigit).ToArray());

        private static string NormalizeSeverity(string? severity)
        {
            var value = (severity ?? string.Empty).Trim();
            if (int.TryParse(value, out var number))
            {
                return number switch
                {
                    0 => "Info",
                    1 => "Low",
                    2 => "Medium",
                    3 => "High",
                    4 => "Severe",
                    _ => "Unknown"
                };
            }

            return value.ToLowerInvariant() switch
            {
                "critical" or "severe" => "Severe",
                "high" => "High",
                "medium" => "Medium",
                "low" => "Low",
                "info" or "informational" or "information" => "Info",
                _ => "Unknown"
            };
        }

        private static bool IsUnavailableValue(string? value) =>
            string.IsNullOrWhiteSpace(value) ||
            Regex.IsMatch(value.Trim(), "^(n\\/?a|none|not applicable)$", RegexOptions.IgnoreCase);
    }
}
