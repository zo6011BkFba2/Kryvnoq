using System;
using System.Collections.Generic;
using System.Data;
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
    // Both formats are normalized into one model so preview, import, search, and triage share consistent fields.
    public class NessusParserService : INessusParser
    {
        private readonly AppDbContext _db;
        private readonly ILogger<NessusParserService> _logger;

        public NessusParserService(AppDbContext db, ILogger<NessusParserService> logger)
        {
            _db = db;
            _logger = logger;
        }

        // The extension is only an early allowlist; parsing still validates the file contents and structure.
        public bool IsSupportedFile(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            return ext == ".nessus" || ext == ".xml" || ext == ".csv";
        }

        // Preview deliberately shares the import parser so its duplicate and skipped-row counts match the eventual save.
        public Task<ScanImportResult> PreviewAsync(
            Stream fileStream,
            string fileName,
            CancellationToken cancellationToken = default) =>
            ParseAsync(fileStream, fileName, persist: false, cancellationToken);

        // Persisted batches can precede a later parse error, so the enclosing transaction must span the whole file.
        public async Task<ScanImportResult> ParseAndSaveAsync(
            Stream fileStream,
            string fileName,
            CancellationToken cancellationToken = default)
        {
            // Batches are saved as parsing proceeds; one transaction prevents malformed trailing input leaving partial rows.
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var result = await ParseAsync(fileStream, fileName, persist: true, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }

        private async Task<ScanImportResult> ParseAsync(
            Stream fileStream,
            string fileName,
            bool persist,
            CancellationToken cancellationToken)
        {
            if (!IsSupportedFile(fileName)) throw new ArgumentException("Unsupported file type", nameof(fileName));

            return Path.GetExtension(fileName).Equals(".csv", StringComparison.OrdinalIgnoreCase)
                ? await ParseCsvAsync(fileStream, persist, cancellationToken)
                : await ParseXmlAsync(fileStream, persist, cancellationToken);
        }

        private async Task<ScanImportResult> ParseCsvAsync(Stream fileStream, bool persist, CancellationToken cancellationToken)
        {
            // Nessus CSV fields may contain quoted commas or line breaks; the parser preserves them rather than splitting naively.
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
            var seen = new Dictionary<string, Vulnerability>(StringComparer.Ordinal);
            while (!parser.EndOfData)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fields = parser.ReadFields();
                if (fields is null)
                {
                    skippedRows++;
                    continue;
                }

                var host = GetField(fields, headerMap, "host", "hostname", "ipaddress");
                var cve = GetField(fields, headerMap, "cve", "cves");
                var pluginId = GetField(fields, headerMap, "pluginid");
                var pluginName = GetField(fields, headerMap, "pluginname", "name");
                var description = GetField(fields, headerMap, "description") ?? GetField(fields, headerMap, "synopsis");
                // plugin_output is what the scanner observed; never present it as a vendor fix when solution is absent.
                var evidence = FormatEvidence(
                    GetField(fields, headerMap, "pluginoutput"),
                    GetField(fields, headerMap, "port"),
                    GetField(fields, headerMap, "protocol"));
                var remediationValue = GetField(fields, headerMap, "solution", "remediation");
                var remediation = IsUnavailableValue(remediationValue) ? null : remediationValue;

                if (string.IsNullOrWhiteSpace(host) ||
                    (string.IsNullOrWhiteSpace(pluginId) && string.IsNullOrWhiteSpace(cve)))
                {
                    skippedRows++;
                    continue;
                }

                parsedRows++;
                batch.Add(new Vulnerability
                {
                    Host = host,
                    CVE = string.IsNullOrWhiteSpace(cve) ? null : cve,
                    PluginId = pluginId,
                    PluginName = pluginName,
                    Severity = NormalizeSeverity(GetField(fields, headerMap, "risk", "severity", "riskfactor")),
                    Status = "Active",
                    Description = description,
                    Evidence = evidence,
                    Remediation = remediation,
                    DeduplicationKey = Vulnerability.CreateDeduplicationKey(host, pluginId, cve)
                });

                if (batch.Count >= 200)
                {
                    var batchResult = await SaveBatchAsync(batch, persist, seen, cancellationToken);
                    importedRows += batchResult.ImportedRows;
                    duplicateRows += batchResult.DuplicateRows;
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                var batchResult = await SaveBatchAsync(batch, persist, seen, cancellationToken);
                importedRows += batchResult.ImportedRows;
                duplicateRows += batchResult.DuplicateRows;
            }

            return new ScanImportResult(parsedRows, importedRows, duplicateRows, skippedRows);
        }

        private async Task<ScanImportResult> ParseXmlAsync(Stream fileStream, bool persist, CancellationToken cancellationToken)
        {
            var vulnerabilities = new List<Vulnerability>();
            const int batchSize = 200;
            var seen = new Dictionary<string, Vulnerability>(StringComparer.Ordinal);
            var parsedRows = 0;
            var skippedRows = 0;
            var importedRows = 0;
            var duplicateRows = 0;

            try
            {
                var settings = new System.Xml.XmlReaderSettings
                {
                    // Scan files are untrusted input; prohibiting DTDs and external resolution blocks XXE-style file/network reads.
                    DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                    XmlResolver = null,
                    IgnoreComments = true,
                    IgnoreWhitespace = true
                };
                using var reader = System.Xml.XmlReader.Create(fileStream, settings);

                while (reader.ReadToFollowing("ReportHost"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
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
                        _logger.LogError(xex, "Failed to load ReportHost subtree; aborting import.");
                        throw;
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
                        cancellationToken.ThrowIfCancellationRequested();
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

                            // A missing vendor solution stays empty; synopsis/description/evidence describe the issue, not its fix.
                            string? remediation = null;
                            var solutionElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "solution", StringComparison.OrdinalIgnoreCase));
                            if (solutionElem != null && !IsUnavailableValue(solutionElem.Value))
                                remediation = solutionElem.Value.Trim();

                            var descriptionElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "description", StringComparison.OrdinalIgnoreCase))
                                ?? item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "synopsis", StringComparison.OrdinalIgnoreCase));
                            var description = descriptionElem is not null && !IsUnavailableValue(descriptionElem.Value)
                                ? descriptionElem.Value.Trim()
                                : null;
                            var outputElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "plugin_output", StringComparison.OrdinalIgnoreCase));
                            var evidence = outputElem is not null && !IsUnavailableValue(outputElem.Value)
                                ? outputElem.Value.Trim()
                                : null;
                            evidence = FormatEvidence(evidence, (string?)item.Attribute("port"), (string?)item.Attribute("protocol"));

                            var vuln = new Vulnerability
                            {
                                CVE = cve,
                                PluginId = pluginId?.Trim(),
                                PluginName = pluginName?.Trim(),
                                Host = string.IsNullOrWhiteSpace(host) ? null : host,
                                Severity = severity,
                                Status = status,
                                Description = description,
                                Evidence = evidence,
                                Remediation = remediation,
                                DeduplicationKey = Vulnerability.CreateDeduplicationKey(host, pluginId, cve)
                            };

                            if (string.IsNullOrWhiteSpace(vuln.Host) ||
                                (string.IsNullOrWhiteSpace(vuln.PluginId) && string.IsNullOrWhiteSpace(vuln.CVE)))
                            {
                                skippedRows++;
                                continue;
                            }

                            parsedRows++;
                            vulnerabilities.Add(vuln);

                            if (vulnerabilities.Count >= batchSize)
                            {
                                var batchResult = await SaveBatchAsync(vulnerabilities, persist, seen, cancellationToken);
                                importedRows += batchResult.ImportedRows;
                                duplicateRows += batchResult.DuplicateRows;
                                vulnerabilities.Clear();
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to parse a ReportItem; aborting import.");
                            throw;
                        }
                    }
                }

                if (vulnerabilities.Count > 0)
                {
                    var batchResult = await SaveBatchAsync(vulnerabilities, persist, seen, cancellationToken);
                    importedRows += batchResult.ImportedRows;
                    duplicateRows += batchResult.DuplicateRows;
                }

                return new ScanImportResult(parsedRows, importedRows, duplicateRows, skippedRows);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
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
            Dictionary<string, Vulnerability> seen,
            CancellationToken cancellationToken)
        {
            var hosts = vulnerabilities
                .Select(v => (v.Host ?? string.Empty).Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var existingQuery = _db.Vulnerabilities
                .Where(v => hosts.Contains((v.Host ?? string.Empty).Trim().ToUpper()))
                .AsQueryable();
            if (!persist)
                existingQuery = existingQuery.AsNoTracking();
            var existing = await existingQuery.ToListAsync(cancellationToken);
            // Limit the database lookup to hosts in this batch, then compare canonical keys rather than display text.
            var existingByKey = existing.ToDictionary(
                v => Vulnerability.CreateDeduplicationKey(v.Host, v.PluginId, v.CVE),
                StringComparer.Ordinal);
            var toAdd = new List<Vulnerability>();
            var hasExistingUpdates = false;
            var duplicateRows = 0;
            foreach (var vulnerability in vulnerabilities)
            {
                var key = Vulnerability.CreateDeduplicationKey(
                    vulnerability.Host,
                    vulnerability.PluginId,
                    vulnerability.CVE);
                if (seen.TryGetValue(key, out var previouslySeen))
                {
                    previouslySeen.Evidence = MergeEvidence(previouslySeen.Evidence, vulnerability.Evidence);
                    if (persist)
                        RefreshScannerMetadata(previouslySeen, vulnerability, includeEvidence: false);
                    duplicateRows++;
                    continue;
                }

                vulnerability.DeduplicationKey = key;
                if (existingByKey.TryGetValue(key, out var existingFinding))
                {
                    if (persist)
                        hasExistingUpdates |= RefreshScannerMetadata(existingFinding, vulnerability);
                    seen.Add(key, existingFinding);
                    duplicateRows++;
                }
                else
                {
                    toAdd.Add(vulnerability);
                    seen.Add(key, vulnerability);
                }
            }

            if (persist && toAdd.Count > 0)
                await _db.Vulnerabilities.AddRangeAsync(toAdd, cancellationToken);
            if (persist && (toAdd.Count > 0 || hasExistingUpdates))
                await _db.SaveChangesAsync(cancellationToken);

            return (toAdd.Count, duplicateRows);
        }

        private static bool RefreshScannerMetadata(Vulnerability existing, Vulnerability incoming, bool includeEvidence = true)
        {
            var changed = false;
            changed |= ReplaceWhenAvailable(existing.PluginName, incoming.PluginName, value => existing.PluginName = value);
            changed |= ReplaceWhenAvailable(existing.Description, incoming.Description, value => existing.Description = value);
            if (incoming.Remediation is null && existing.Remediation is not null)
            {
                existing.Remediation = null;
                changed = true;
            }
            else
            {
                changed |= ReplaceWhenAvailable(existing.Remediation, incoming.Remediation, value => existing.Remediation = value);
            }
            changed |= ReplaceWhenAvailable(existing.Severity, incoming.Severity, value => existing.Severity = value);
            if (includeEvidence)
                changed |= ReplaceWhenAvailable(existing.Evidence, incoming.Evidence, value => existing.Evidence = value);
            if (string.Equals(existing.Status, "Remediated", StringComparison.OrdinalIgnoreCase))
            {
                existing.Status = "Active";
                changed = true;
            }
            return changed;
        }

        private static bool ReplaceWhenAvailable(string? current, string? incoming, Action<string> assign)
        {
            if (string.IsNullOrWhiteSpace(incoming) || string.Equals(current, incoming, StringComparison.Ordinal))
                return false;
            assign(incoming.Trim());
            return true;
        }

        private static string? MergeEvidence(string? existing, string? incoming)
        {
            if (string.IsNullOrWhiteSpace(incoming))
                return existing;
            var entries = (existing ?? string.Empty).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
                .Concat(incoming.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
                .Select(value => value.Trim())
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal);
            return string.Join("\n\n", entries);
        }

        private static string? FormatEvidence(string? evidence, string? port, string? protocol)
        {
            if (string.IsNullOrWhiteSpace(evidence))
                return null;
            var endpoint = new[]
            {
                string.IsNullOrWhiteSpace(port) ? null : $"port {port.Trim()}",
                string.IsNullOrWhiteSpace(protocol) ? null : protocol.Trim().ToLowerInvariant()
            };
            var label = string.Join('/', endpoint.Where(value => value is not null));
            return label.Length == 0 ? evidence.Trim() : $"[{label}]\n{evidence.Trim()}";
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
