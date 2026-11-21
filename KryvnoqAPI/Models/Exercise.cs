using System.ComponentModel.DataAnnotations;

namespace KryvnoqAPI.Models;

public sealed class Exercise
{
    [Key]
    [MaxLength(100)]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [Required]
    [MaxLength(250)]
    public string Title { get; set; } = "";

    [Required]
    [MaxLength(50)]
    public string Difficulty { get; set; } = "Beginner";

    [Required]
    public string Scenario { get; set; } = "";

    [Required]
    public string Question { get; set; } = "";

    [Required]
    public string OptionsJson { get; set; } = "[]";

    [Required]
    public string CorrectAnswer { get; set; } = "";

    public string? Hint { get; set; }

    [Required]
    public string Explanation { get; set; } = "";

    [Required]
    [MaxLength(32)]
    public string ExerciseType { get; set; } = "SingleChoice";

    public string? ArtifactContent { get; set; }

    public int? TutorialId { get; set; }
    public Tutorial? Tutorial { get; set; }
}
