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
    public string MatchBadge => MatchType is "Direct CVE Match" or "Category Match" ? MatchType : "";
    public bool HasMatchBadge => !string.IsNullOrWhiteSpace(MatchBadge);
}

public sealed record PracticeExerciseChoice(string Id, string Title, bool IsSelected, ICommand SelectCommand);
