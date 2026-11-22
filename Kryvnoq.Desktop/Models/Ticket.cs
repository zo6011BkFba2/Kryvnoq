using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;

namespace Kryvnoq.Desktop.Models
{
    public record Ticket(
        string Id,
        string Title,
        string? PluginId,
        string? PluginName,
        string? Cve,
        string Priority,
        string Status,
        string Host,
        string? Description,
        string? Evidence,
        string? Remediation,
        string? TriageNote,
        Thickness RowPadding)
    {
        public int AffectedHostCount { get; init; } = 1;
        public int ActiveHostCount { get; init; }
        public int RemediatedHostCount { get; init; }
        public IReadOnlyList<FindingHost> Hosts { get; init; } = [];
        public bool HasMultipleAffectedHosts => AffectedHostCount > 1;
        public string AffectedHostsBadgeTag => HasMultipleAffectedHosts ? "Multiple" : "Single";
        public string StatusBadgeTag => Status.StartsWith("Partially Remediated", StringComparison.OrdinalIgnoreCase)
            ? "PartiallyRemediated"
            : Status switch
            {
                "Active" => "Active",
                "Remediated" or "Resolved" => "Remediated",
                "False Positive" => "FalsePositive",
                "Accepted Risk" => "AcceptedRisk",
                _ => "Other"
            };
        public string AffectedHostsLabel => AffectedHostCount == 1 ? $"{Host} · 1 host" : $"{AffectedHostCount} hosts · {Host}";
        public string AffectedHostsTooltip => AffectedHostCount > 1
            ? $"Blast radius: {AffectedHostCount} affected hosts{Environment.NewLine}{string.Join(Environment.NewLine, Hosts.Select(item => $"{item.Host} — {item.Status}"))}"
            : Host;
        public string PriorityTooltip => Priority.ToLowerInvariant() switch
        {
            "critical" or "severe" => "Critical / Severe: Immediate triage and containment priority—verify exposure and escalate promptly.",
            "high" => "High: Promptly validate exposure and prioritize remediation based on asset criticality.",
            "medium" => "Medium: Investigate and schedule remediation according to risk and business context.",
            "low" => "Low: Review the evidence and address through routine remediation planning.",
            "info" => "Informational: Review as context; this finding may not represent an exploitable vulnerability.",
            _ => "Unknown severity: Review the scanner evidence and validate the risk before prioritizing."
        };
        public string StatusTooltip => Status.ToLowerInvariant() switch
        {
            "active" => "Active: The finding is currently open and still requires investigation or remediation.",
            var status when status.StartsWith("partially remediated", StringComparison.Ordinal) =>
                "Partially Remediated: Some affected hosts are fixed, but at least one host remains open.",
            "remediated" or "resolved" => "Remediated: The affected host or hosts have been addressed; verify with a follow-up scan.",
            "false positive" => "False Positive: An analyst determined the finding does not apply; record the supporting evidence.",
            "accepted risk" => "Accepted Risk: The organization has explicitly accepted the exposure; document the rationale and review date.",
            _ => "Review this triage disposition and its supporting note."
        };
    }

    public sealed record FindingHost(
        int Id,
        string Host,
        string Severity,
        string Status,
        string? Evidence,
        string? TriageNote);
}
