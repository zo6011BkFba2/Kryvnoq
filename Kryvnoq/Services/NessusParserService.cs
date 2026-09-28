using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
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

            XDocument doc;
            try
            {
                // Load the XML document from stream
                doc = XDocument.Load(fileStream);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load Nessus XML document");
                throw;
            }

            // Find report hosts
            // Nessus files typically have: /NessusClientData_v2/Report/ReportHost/ReportItem
            var ns = doc.Root?.GetDefaultNamespace();

            IEnumerable<XElement> reportHosts = Enumerable.Empty<XElement>();
            if (doc.Root == null)
            {
                return 0;
            }

            // Try common paths
            reportHosts = doc.Descendants().Where(e => string.Equals(e.Name.LocalName, "ReportHost", StringComparison.OrdinalIgnoreCase));

            var vulnerabilities = new List<Vulnerability>();

            foreach (var hostElem in reportHosts)
            {
                var hostName = hostElem.Attribute("name")?.Value ?? hostElem.Element("HostName")?.Value ?? string.Empty;

                var reportItems = hostElem.Elements().Where(e => string.Equals(e.Name.LocalName, "ReportItem", StringComparison.OrdinalIgnoreCase));
                foreach (var item in reportItems)
                {
                    try
                    {
                        // CVE: may be in child elements named cve
                        string? cve = null;
                        var cveElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "cve", StringComparison.OrdinalIgnoreCase));
                        if (cveElem != null)
                        {
                            cve = cveElem.Value?.Trim();
                        }

                        // Severity: attribute 'severity' often numeric (0-4)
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
                            // maybe text node like "High"
                            var sevElem = item.Descendants().FirstOrDefault(d => string.Equals(d.Name.LocalName, "severity", StringComparison.OrdinalIgnoreCase));
                            if (sevElem != null) severity = sevElem.Value?.Trim() ?? severity;
                        }

                        // Status: Nessus doesn't include remediation status; default to Open
                        var status = "Open";

                        // Mitigation: try 'solution' element or 'plugin_output' or 'synopsis'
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

                        var vuln = new Vulnerability
                        {
                            CVE = string.IsNullOrWhiteSpace(cve) ? null : cve,
                            Host = string.IsNullOrWhiteSpace(hostName) ? null : hostName,
                            Severity = severity,
                            Status = status,
                            Mitigation = mitigation
                        };

                        vulnerabilities.Add(vuln);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Skipping a ReportItem due to parse error");
                    }
                }
            }

            if (vulnerabilities.Count == 0)
            {
                return 0;
            }

            // Persist to database
            try
            {
                await _db.Vulnerabilities.AddRangeAsync(vulnerabilities);
                var saved = await _db.SaveChangesAsync();
                return vulnerabilities.Count;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save parsed vulnerabilities to database");
                throw;
            }
        }
    }
}
