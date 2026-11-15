using Avalonia;

namespace CapstoneFrontend.Models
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
        Thickness RowPadding);
}
