using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using CapstoneFrontend.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CapstoneFrontend.ViewModels;

public partial class ExercisesPageViewModel : ViewModelBase
{
    private readonly SettingsPageViewModel _settings;
    private readonly HashSet<string> _completedExerciseIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _previousCorrectOptionIndexes = new(StringComparer.OrdinalIgnoreCase);

    public List<string> DifficultyLevels => _settings.Difficulty;
    public ObservableCollection<ExerciseDefinition> Exercises { get; } = [];
    public ObservableCollection<ExerciseOption> AttemptOptions { get; } = [];
    public bool IsExercisesEmpty => Exercises.Count == 0;
    public string ProgressText => $"Completed {_completedExerciseIds.Count} of {ExerciseCatalog.All.Count} exercises.";
    public bool ShowHints => _settings.ShowHints;
    public string HintText => SelectedExercise?.Hint ?? string.Empty;
    public bool HasSelectedExercise => SelectedExercise is not null;
    public bool IsSelectedExerciseCompleted => SelectedExercise is not null && _completedExerciseIds.Contains(SelectedExercise.Id);
    public bool CanCheckAnswer => SelectedExercise is not null && !IsSelectedExerciseCompleted && SelectedAnswer is not null;
    public bool CanRetryAnswer => _isAnswerIncorrect && !IsSelectedExerciseCompleted;
    public string CompletionText => IsSelectedExerciseCompleted ? "Completed" : "Not completed";

    [ObservableProperty]
    private string _selectedDifficulty = "Beginner";

    [ObservableProperty]
    private ExerciseDefinition? _selectedExercise;

    [ObservableProperty]
    private ExerciseOption? _selectedAnswer;

    [ObservableProperty]
    private string _answerFeedback = "";

    [ObservableProperty]
    private string _progressMessage = "";

    [ObservableProperty]
    private bool _isAnswerIncorrect;

    public ExercisesPageViewModel(SettingsPageViewModel settings)
    {
        _settings = settings;
        _selectedDifficulty = settings.SelectedDifficulty;
        LoadProgress();
        settings.PropertyChanged += OnSettingsChanged;
        settings.ExerciseProgressResetRequested += (_, _) => ResetCompletedExercises();
        RefreshExercises();
    }

    partial void OnSelectedDifficultyChanged(string value)
    {
        if (_settings.SelectedDifficulty != value)
            _settings.SelectedDifficulty = value;
        RefreshExercises();
    }

    partial void OnSelectedExerciseChanged(ExerciseDefinition? value)
    {
        SelectedAnswer = null;
        AnswerFeedback = "";
        IsAnswerIncorrect = false;
        ShuffleOptions(value);
        OnPropertyChanged(nameof(HasSelectedExercise));
        OnPropertyChanged(nameof(HintText));
        OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
        OnPropertyChanged(nameof(CompletionText));
        OnPropertyChanged(nameof(CanCheckAnswer));
        OnPropertyChanged(nameof(CanRetryAnswer));
    }

    partial void OnSelectedAnswerChanged(ExerciseOption? value) => OnPropertyChanged(nameof(CanCheckAnswer));
    partial void OnIsAnswerIncorrectChanged(bool value) => OnPropertyChanged(nameof(CanRetryAnswer));

    [RelayCommand]
    private void CheckAnswer()
    {
        if (!CanCheckAnswer || SelectedExercise is not { } exercise)
            return;

        if (SelectedAnswer is not null &&
            string.Equals(SelectedAnswer.Text, exercise.CorrectAnswer, StringComparison.Ordinal))
        {
            IsAnswerIncorrect = false;
            _completedExerciseIds.Add(exercise.Id);
            AnswerFeedback = $"Correct. {exercise.Explanation}";
            SaveProgress();
            OnPropertyChanged(nameof(ProgressText));
            OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
            OnPropertyChanged(nameof(CompletionText));
            OnPropertyChanged(nameof(CanCheckAnswer));
        }
        else
        {
            IsAnswerIncorrect = true;
            AnswerFeedback = SelectedAnswer?.Feedback ?? "Choose an answer to see its feedback.";
        }
    }

    [RelayCommand]
    private void RetryAnswer()
    {
        if (!CanRetryAnswer)
            return;

        SelectedAnswer = null;
        AnswerFeedback = "";
        IsAnswerIncorrect = false;
        ShuffleOptions(SelectedExercise);
    }

    [RelayCommand]
    private void ResetProgress() => ResetCompletedExercises();

    public void ResetCompletedExercises()
    {
        _completedExerciseIds.Clear();
        SelectedAnswer = null;
        AnswerFeedback = "";
        IsAnswerIncorrect = false;
        ShuffleOptions(SelectedExercise);
        SaveProgress();
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
        OnPropertyChanged(nameof(CompletionText));
        OnPropertyChanged(nameof(CanCheckAnswer));
        OnPropertyChanged(nameof(CanRetryAnswer));
        ProgressMessage = "Exercise progress reset.";
    }

    private void ShuffleOptions(ExerciseDefinition? exercise)
    {
        AttemptOptions.Clear();
        if (exercise is null)
            return;

        var shuffledOptions = exercise.Options.ToList();
        for (var index = shuffledOptions.Count - 1; index > 0; index--)
        {
            var swapIndex = Random.Shared.Next(index + 1);
            (shuffledOptions[index], shuffledOptions[swapIndex]) = (shuffledOptions[swapIndex], shuffledOptions[index]);
        }

        var correctIndex = shuffledOptions.FindIndex(option =>
            string.Equals(option.Text, exercise.CorrectAnswer, StringComparison.Ordinal));
        if (_previousCorrectOptionIndexes.TryGetValue(exercise.Id, out var previousIndex) &&
            shuffledOptions.Count > 1 && correctIndex == previousIndex)
        {
            var swapIndex = Random.Shared.Next(shuffledOptions.Count - 1);
            if (swapIndex >= correctIndex)
                swapIndex++;
            (shuffledOptions[correctIndex], shuffledOptions[swapIndex]) =
                (shuffledOptions[swapIndex], shuffledOptions[correctIndex]);
            correctIndex = swapIndex;
        }

        _previousCorrectOptionIndexes[exercise.Id] = correctIndex;
        foreach (var option in shuffledOptions)
            AttemptOptions.Add(option);
    }

    private void RefreshExercises()
    {
        var previousId = SelectedExercise?.Id;
        var filteredExercises = ExerciseCatalog.All
            .Where(exercise => string.Equals(exercise.Difficulty, SelectedDifficulty, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Exercises.Clear();
        foreach (var exercise in filteredExercises)
            Exercises.Add(exercise);
        OnPropertyChanged(nameof(IsExercisesEmpty));

        SelectedExercise = previousId is null
            ? Exercises.FirstOrDefault()
            : Exercises.FirstOrDefault(exercise => exercise.Id == previousId) ?? Exercises.FirstOrDefault();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsPageViewModel.SelectedDifficulty) &&
            SelectedDifficulty != _settings.SelectedDifficulty)
        {
            SelectedDifficulty = _settings.SelectedDifficulty;
        }

        if (e.PropertyName == nameof(SettingsPageViewModel.ShowHints))
            OnPropertyChanged(nameof(ShowHints));
    }

    private void LoadProgress()
    {
        try
        {
            var path = GetProgressPath();
            if (!File.Exists(path))
                return;

            var savedIds = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [];
            var knownIds = ExerciseCatalog.All.Select(exercise => exercise.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var id in savedIds.Where(knownIds.Contains))
                _completedExerciseIds.Add(id);
            OnPropertyChanged(nameof(ProgressText));
        }
        catch (Exception ex)
        {
            ProgressMessage = $"Could not load exercise progress: {ex.Message}";
        }
    }

    private void SaveProgress()
    {
        try
        {
            var path = GetProgressPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(_completedExerciseIds.ToList()));
            ProgressMessage = "Progress saved locally.";
        }
        catch (Exception ex)
        {
            ProgressMessage = $"Could not save exercise progress: {ex.Message}";
        }
    }

    private static string GetProgressPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Kryvnoq",
        "exercise-progress.json");
}
