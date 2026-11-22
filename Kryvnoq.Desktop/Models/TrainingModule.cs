using System.Collections.Generic;
using System.Windows.Input;

namespace Kryvnoq.Desktop.Models;

public sealed record TrainingModule(
    string Key,
    string Title,
    string Difficulty,
    string? TutorialTitle,
    string? TutorialSummary,
    string? TutorialInstructions,
    string? MatchType,
    string? MatchReason,
    IReadOnlyList<ExerciseDefinition> Exercises,
    bool IsCompleted,
    int? TutorialId = null)
{
    public bool HasTutorial => !string.IsNullOrWhiteSpace(TutorialTitle);
    public bool HasExercises => Exercises.Count > 0;
    public bool HasMultipleExercises => Exercises.Count > 1;
    public string CompletionMarker => IsCompleted ? "✓" : "";
    public string ExerciseCountText => Exercises.Count == 1 ? "1 exercise" : $"{Exercises.Count} exercises";
    public string MatchBadge => MatchType is "Direct CVE Match" or "Category Match" or "General OWASP Reference" ? MatchType : "";
    public bool HasMatchBadge => !string.IsNullOrWhiteSpace(MatchBadge);
    public string DifficultyTooltip => Difficulty switch
    {
        "Beginner" => "Beginner: introductory concepts and guided analyst decisions.",
        "Intermediate" => "Intermediate: apply established analysis techniques to realistic scenarios.",
        "Advanced" => "Advanced: handle complex evidence and higher-impact response decisions.",
        "Mixed" => "Mixed: this module contains exercises at more than one difficulty level.",
        _ => "Guide: a reference module without linked practice exercises."
    };
    public string MatchTooltip => MatchType switch
    {
        "Direct CVE Match" => "Direct CVE match: this guide explicitly references the finding's CVE identifier.",
        "Category Match" => "Category match: this guide covers the OWASP risk category associated with the finding.",
        "General OWASP Reference" => "General OWASP reference: no direct CVE or category guide was identified; this is broader background guidance.",
        _ => "Relevance of this training module to the selected finding."
    };
}

public sealed record PracticeExerciseChoice(string Id, string Title, bool IsSelected, ICommand SelectCommand);
