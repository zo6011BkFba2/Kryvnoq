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
    string? RelatedTutorialTitle = null,
    string ExerciseType = "SingleChoice",
    string? ArtifactContent = null);

public sealed record ExerciseOption(string Text, string Feedback);

public sealed partial class AttemptOption : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private int _position;
    public ExerciseOption Option { get; }
    public string Text => Option.Text;
    public string Feedback => Option.Feedback;
    public string PositionLabel => Position.ToString();
    public int Position
    {
        get => _position;
        set
        {
            if (SetProperty(ref _position, value))
                OnPropertyChanged(nameof(PositionLabel));
        }
    }
    public System.Windows.Input.ICommand? MoveUpCommand { get; set; }
    public System.Windows.Input.ICommand? MoveDownCommand { get; set; }

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _isSelected;

    public AttemptOption(ExerciseOption option) => Option = option;
}
