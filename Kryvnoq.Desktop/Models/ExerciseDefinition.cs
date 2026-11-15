using System.Collections.Generic;

namespace Kryvnoq.Desktop.Models;

public sealed record ExerciseDefinition(
    string Id,
    string Title,
    string Difficulty,
    string Scenario,
    string Question,
    IReadOnlyList<ExerciseOption> Options,
    string CorrectAnswer,
    string Hint,
    string Explanation,
    int? TutorialId = null,
    string? RelatedTutorialTitle = null);

public sealed record ExerciseOption(string Text, string Feedback);
