using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using Kryvnoq.Data;
using Kryvnoq.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kryvnoq.Services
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
            return ext == ".nessus" || ext == ".xml";
        }

        public async Task<int> ParseAndSaveAsync(Stream fileStream, string fileName)
        {
            if (!IsSupportedFile(fileName)) throw new ArgumentException("Unsupported file type", nameof(fileName));

            // Stream-parse the Nessus XML to avoid loading entire document into memory and
            // to process host/reportitem elements incrementally.
            var vulnerabilities = new List<Vulnerability>();
            const int batchSize = 200;

            try
            {
                var settings = new System.Xml.XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true };
                using var reader = System.Xml.XmlReader.Create(fileStream, settings);

                int totalSaved = 0;
                while (reader.ReadToFollowing("ReportHost"))
                {
                    // Create a subtree reader and ensure it's positioned before loading
                    using var sub = reader.ReadSubtree();
                    // Advance the subtree reader to the element
                    if (!sub.Read())
                    {
                        _logger.LogWarning("Empty ReportHost subtree encountered, skipping.");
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
                        continue;
                    }

                    var hostName = hostElem.Attribute("name")?.Value ?? hostElem.Element("HostName")?.Value ?? string.Empty;

                    var reportItems = hostElem.Elements().Where(e => string.Equals(e.Name.LocalName, "ReportItem", StringComparison.OrdinalIgnoreCase));
                    foreach (var item in reportItems)
                    {
                        try
                        {
                                // Collect CVE information from any descendant elements that mention 'cve'.
                                // Some Nessus files put CVE entries in multiple nodes or a parent node; join them if present.
                                string? cve = null;
                                var cveElems = item.Descendants().Where(d => d.Name.LocalName != null && d.Name.LocalName.IndexOf("cve", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                                if (cveElems.Count > 0)
                                {
                                    var parts = cveElems.Select(x => x.Value?.Trim()).Where(s => !string.IsNullOrEmpty(s));
                                    cve = string.Join(";", parts);
                                }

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
                                    4 => "Critical",
                                    _ => "Unknown"
                                };
                            }
                            else
                            {
                                var sevElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "severity", StringComparison.OrdinalIgnoreCase));
                                if (sevElem != null) severity = sevElem.Value?.Trim() ?? severity;
                            }

                            var status = "Open";

                                string? mitigation = null;
                                var solutionElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "solution", StringComparison.OrdinalIgnoreCase));
                                if (solutionElem != null) mitigation = solutionElem.Value?.Trim();
                                else
                                {
                                    var pluginOutput = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "plugin_output", StringComparison.OrdinalIgnoreCase));
                                    if (pluginOutput != null) mitigation = pluginOutput.Value?.Trim();
                                    else
                                    {
                                        var syn = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "synopsis", StringComparison.OrdinalIgnoreCase));
                                        if (syn != null) mitigation = syn.Value?.Trim();
                                    }
                                }

                                // Normalize trivial/placeholder mitigation values (e.g., "n/a", "N/A", "none") to null
                                if (!string.IsNullOrWhiteSpace(mitigation))
                                {
                                    var m = mitigation.Trim();
                                    if (Regex.IsMatch(m, "^(n\\/?a|none|not applicable)$", RegexOptions.IgnoreCase))
                                    {
                                        mitigation = null;
                                    }
                                }

                                var vuln = new Vulnerability
                                {
                                    CVE = string.IsNullOrWhiteSpace(cve) ? null : cve,
                                    Host = string.IsNullOrWhiteSpace(hostName) ? null : hostName,
                                    Severity = severity,
                                    Status = status,
                                    Mitigation = mitigation
                                };

                                // Skip entries that have no CVE and no meaningful mitigation text.
                                // Some Nessus output contains generic informational items without remediation or identifiers; skip those.
                                if (string.IsNullOrWhiteSpace(vuln.CVE) && string.IsNullOrWhiteSpace(vuln.Mitigation))
                                {
                                    // nothing meaningful to store for this ReportItem
                                    continue;
                                }

                                vulnerabilities.Add(vuln);

                                if (vulnerabilities.Count >= batchSize)
                                {
                                    // De-duplicate against existing DB rows to avoid inserting duplicates
                                    var hosts = vulnerabilities.Select(x => x.Host ?? string.Empty).Distinct().ToList();
                                    var existing = await _db.Vulnerabilities.AsNoTracking().Where(v => hosts.Contains(v.Host ?? string.Empty)).ToListAsync();
                                    var existingKeys = new HashSet<string>(existing.Select(e => $"{e.Host}||{e.CVE}||{e.Mitigation}"), StringComparer.OrdinalIgnoreCase);

                                    var toAdd = new List<Vulnerability>();
                                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                    foreach (var cand in vulnerabilities)
                                    {
                                        var key = $"{cand.Host}||{cand.CVE}||{cand.Mitigation}";
                                        if (existingKeys.Contains(key) || seen.Contains(key)) continue;
                                        seen.Add(key);
                                        toAdd.Add(cand);
                                    }

                                    if (toAdd.Count > 0)
                                    {
                                        await _db.Vulnerabilities.AddRangeAsync(toAdd);
                                        await _db.SaveChangesAsync();
                                        totalSaved += toAdd.Count;
                                    }

                                    vulnerabilities.Clear();
                                }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Skipping a ReportItem due to parse error");
                        }
                    }
                }

                // Save any remaining vulnerabilities (apply same de-duplication as above)
                if (vulnerabilities.Count > 0)
                {
                    var hosts = vulnerabilities.Select(x => x.Host ?? string.Empty).Distinct().ToList();
                    var existing = await _db.Vulnerabilities.AsNoTracking().Where(v => hosts.Contains(v.Host ?? string.Empty)).ToListAsync();
                    var existingKeys = new HashSet<string>(existing.Select(e => $"{e.Host}||{e.CVE}||{e.Mitigation}"), StringComparer.OrdinalIgnoreCase);

                    var toAdd = new List<Vulnerability>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var cand in vulnerabilities)
                    {
                        var key = $"{cand.Host}||{cand.CVE}||{cand.Mitigation}";
                        if (existingKeys.Contains(key) || seen.Contains(key)) continue;
                        seen.Add(key);
                        toAdd.Add(cand);
                    }

                    if (toAdd.Count > 0)
                    {
                        await _db.Vulnerabilities.AddRangeAsync(toAdd);
                        await _db.SaveChangesAsync();
                        totalSaved += toAdd.Count;
                    }
                }

                return totalSaved;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to parse and save Nessus file");
                throw;
            }
        }
    }
}
