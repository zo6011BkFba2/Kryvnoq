using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kryvnoq.Desktop.Models;

public sealed record TutorialContentSection(string Heading, IReadOnlyList<TutorialContentBlock> Blocks);

public sealed record TutorialContentBlock(string Text, string Kind, string Marker)
{
    public bool IsStep => Kind == "Step";
    public bool IsCallout => Kind == "Callout";
    public bool HasMarker => IsStep || Kind == "Bullet";
}

public static class TutorialContentFormatter
{
    private static readonly Regex HeadingPattern = new(@"^\s*#{1,6}\s+(?<heading>.+?)\s*#*\s*$", RegexOptions.Compiled);
    private static readonly Regex StepPattern = new(@"^\s*(?<number>\d+)[.)]\s+(?<text>.+)$", RegexOptions.Compiled);
    private static readonly Regex BulletPattern = new(@"^\s*[-*+]\s+(?<text>.+)$", RegexOptions.Compiled);
    private static readonly Regex InlineMarkupPattern = new(@"\*\*(?<bold>.+?)\*\*|__(?<bold>.+?)__|`(?<code>.+?)`", RegexOptions.Compiled);
    private static readonly Regex TechnicalContentPattern = new(
        @"\b(?:Telemetry|Command(?: line)?|Indicator|HTTP(?:\s+\d{3}| status| method)?|DNS|Sysmon|Event ID|Nessus|plugin_output|request ID|status code)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<TutorialContentSection> Parse(string? instructions)
    {
        if (string.IsNullOrWhiteSpace(instructions))
            return [];

        var sections = new List<TutorialContentSection>();
        var heading = "Reference guide";
        var sectionLines = new List<string>();

        void AddSection()
        {
            var isTelemetrySection = string.Equals(
                heading,
                "Telemetry cues, pitfalls, and verification",
                StringComparison.OrdinalIgnoreCase);
            var blocks = ParseBlocks(sectionLines, isTelemetrySection);
            if (blocks.Count > 0)
                sections.Add(new TutorialContentSection(heading, blocks));
            sectionLines.Clear();
        }

        foreach (var line in instructions.Replace("\r\n", "\n", StringComparison.Ordinal)
                     .Replace('\r', '\n').Split('\n'))
        {
            var match = HeadingPattern.Match(line);
            if (!match.Success)
            {
                sectionLines.Add(line);
                continue;
            }

            AddSection();
            heading = CleanInlineMarkup(match.Groups["heading"].Value.Trim());
        }

        AddSection();
        return sections;
    }

    private static List<TutorialContentBlock> ParseBlocks(IEnumerable<string> lines, bool isTelemetrySection)
    {
        var blocks = new List<TutorialContentBlock>();
        var paragraph = new List<string>();

        void AddParagraph()
        {
            if (paragraph.Count == 0)
                return;

            var rawText = CleanInlineMarkup(string.Join(' ', paragraph).Trim());
            var isBlockQuote = rawText.TrimStart().StartsWith('>');
            var text = rawText.TrimStart('>', ' ');
            if (text.Length > 0)
                blocks.Add(new TutorialContentBlock(
                    text,
                    isTelemetrySection || isBlockQuote || IsTechnicalCallout(text) ? "Callout" : "Paragraph",
                    ""));
            paragraph.Clear();
        }

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                AddParagraph();
                continue;
            }

            var step = StepPattern.Match(line);
            if (step.Success)
            {
                AddParagraph();
                var text = CleanInlineMarkup(step.Groups["text"].Value.Trim());
                blocks.Add(new TutorialContentBlock(text, "Step", step.Groups["number"].Value));
                continue;
            }

            var bullet = BulletPattern.Match(line);
            if (bullet.Success)
            {
                AddParagraph();
                var text = CleanInlineMarkup(bullet.Groups["text"].Value.Trim());
                blocks.Add(new TutorialContentBlock(
                    text,
                    isTelemetrySection || IsTechnicalCallout(text) ? "Callout" : "Bullet",
                    "•"));
                continue;
            }

            paragraph.Add(line.Trim());
        }

        AddParagraph();
        return blocks;
    }

    private static bool IsTechnicalCallout(string text) =>
        text.StartsWith('>') || TechnicalContentPattern.IsMatch(text);

    private static string CleanInlineMarkup(string text) => InlineMarkupPattern.Replace(text, match =>
        match.Groups["bold"].Success ? match.Groups["bold"].Value : match.Groups["code"].Value);
}