using System.Collections.Generic;

namespace CapstoneFrontend.Models;

public sealed record ExerciseDefinition(
    string Id,
    string Title,
    string Difficulty,
    string Scenario,
    string Question,
    IReadOnlyList<ExerciseOption> Options,
    string CorrectAnswer,
    string Hint,
    string Explanation);

public sealed record ExerciseOption(string Text, string Feedback);
