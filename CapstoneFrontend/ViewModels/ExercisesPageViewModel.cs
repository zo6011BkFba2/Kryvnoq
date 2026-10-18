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

    public List<string> DifficultyLevels => _settings.Difficulty;
    public ObservableCollection<ExerciseDefinition> Exercises { get; } = [];
    public bool IsExercisesEmpty => Exercises.Count == 0;
    public string ProgressText => $"Completed {_completedExerciseIds.Count} of {ExerciseCatalog.All.Count} exercises.";
    public bool ShowHints => _settings.ShowHints;
    public string HintText => SelectedExercise?.Hint ?? string.Empty;
    public bool HasSelectedExercise => SelectedExercise is not null;
    public bool IsSelectedExerciseCompleted => SelectedExercise is not null && _completedExerciseIds.Contains(SelectedExercise.Id);
    public bool CanCheckAnswer => SelectedExercise is not null && !IsSelectedExerciseCompleted && !string.IsNullOrWhiteSpace(SelectedAnswer);
    public string CompletionText => IsSelectedExerciseCompleted ? "Completed" : "Not completed";

    [ObservableProperty]
    private string _selectedDifficulty = "Beginner";

    [ObservableProperty]
    private ExerciseDefinition? _selectedExercise;

    [ObservableProperty]
    private string? _selectedAnswer;

    [ObservableProperty]
    private string _answerFeedback = "";

    [ObservableProperty]
    private string _progressMessage = "";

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
        OnPropertyChanged(nameof(HasSelectedExercise));
        OnPropertyChanged(nameof(HintText));
        OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
        OnPropertyChanged(nameof(CompletionText));
        OnPropertyChanged(nameof(CanCheckAnswer));
    }

    partial void OnSelectedAnswerChanged(string? value) => OnPropertyChanged(nameof(CanCheckAnswer));

    [RelayCommand]
    private void CheckAnswer()
    {
        if (!CanCheckAnswer || SelectedExercise is not { } exercise)
            return;

        if (string.Equals(SelectedAnswer, exercise.Options[exercise.CorrectOptionIndex], StringComparison.Ordinal))
        {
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
            AnswerFeedback = "Not quite. Review the question and try another answer.";
        }
    }

    [RelayCommand]
    private void ResetProgress() => ResetCompletedExercises();

    public void ResetCompletedExercises()
    {
        _completedExerciseIds.Clear();
        AnswerFeedback = "";
        SaveProgress();
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
        OnPropertyChanged(nameof(CompletionText));
        OnPropertyChanged(nameof(CanCheckAnswer));
        ProgressMessage = "Exercise progress reset.";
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
