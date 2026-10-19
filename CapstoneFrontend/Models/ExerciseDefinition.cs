using System.Collections.Generic;

namespace CapstoneFrontend.Models;

public sealed record ExerciseDefinition(
    string Id,
    string Title,
    string Difficulty,
    string Scenario,
    string Question,
    IReadOnlyList<string> Options,
    int CorrectOptionIndex,
    string Hint,
    string Explanation);
