using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kryvnoq.Desktop.Models;
using Kryvnoq.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Kryvnoq.Desktop.ViewModels;

// Keep answer order, progress, and content-management state together so retries and reloads stay coherent.
public partial class ExercisesPageViewModel : ViewModelBase
{
    private readonly ApiClient _apiClient;
    private readonly SettingsPageViewModel _settings;
    private readonly string _localDataDirectory;
    public InfomationPageViewModel TutorialHubViewModel { get; }
    private readonly HashSet<string> _completedExerciseIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _previousCorrectOptionIndexes = new(StringComparer.OrdinalIgnoreCase);
    private List<ExerciseDefinition> _allExercises = [];
    private bool _isRelatedLearningMode;
    private bool _selectFirstRelatedModule;
    private CancellationTokenSource? _exerciseLoadCancellation;

    // Reuse Settings choices so a new exercise and the active list cannot drift to different difficulty vocabularies.
    public List<string> DifficultyLevels => _settings.Difficulty;
    public List<string> DifficultyFilters { get; } = ["All", "Beginner", "Intermediate", "Advanced"];
    // This is the visible subset; _allExercises retains the API response for quick local difficulty changes.
    public ObservableCollection<ExerciseDefinition> Exercises { get; } = [];
    public ObservableCollection<TrainingModule> TrainingModules { get; } = [];
    public ObservableCollection<PracticeExerciseChoice> PracticeExerciseChoices { get; } = [];
    // Correctness is checked by answer text, so reordering never couples learning logic to a display index.
    public ObservableCollection<ExerciseOption> AttemptOptions { get; } = [];
    public bool IsExercisesEmpty => TrainingModules.Count == 0;
    public string ProgressText => $"{_completedExerciseIds.Count} of {_allExercises.Count} exercises completed";
    public double ProgressPercent => _allExercises.Count == 0 ? 0 : (double)_completedExerciseIds.Count / _allExercises.Count * 100;
    public bool ShowHints => _settings.ShowHints;
    public string HintText => SelectedExercise?.Hint ?? string.Empty;
    public bool HasSelectedExercise => SelectedExercise is not null;
    public bool IsSelectedExerciseCompleted => SelectedExercise is not null && _completedExerciseIds.Contains(SelectedExercise.Id);
    public bool CanCheckAnswer => SelectedExercise is not null && !IsSelectedExerciseCompleted && SelectedAnswer is not null;
    public bool CanRetryAnswer => IsAnswerIncorrect && !IsSelectedExerciseCompleted;
    public string CompletionText => IsSelectedExerciseCompleted ? "Completed" : "Not completed";
    public bool CanDeleteExercise => SelectedExercise is not null;
    public bool HasSelectedModule => SelectedModule is not null;
    public bool HasSelectedTutorial => SelectedModule?.HasTutorial == true;
    public bool HasSelectedModuleExercises => SelectedModule?.HasExercises == true;
    public bool HasTutorialMatchNotice => TutorialHubViewModel.HasTutorialMatchNotice;
    public string TutorialManagementStatus => TutorialHubViewModel.TutorialStatusMessage;
    public string TutorialManagementError => TutorialHubViewModel.TutorialErrorMessage;
    public bool IsTutorialManagementBusy => TutorialHubViewModel.IsTutorialManagementBusy;

    [ObservableProperty]
    private string _selectedDifficulty = "All";

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private TrainingModule? _selectedModule;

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

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isManagementBusy;
    [ObservableProperty] private bool _isAddExerciseOpen;
    [ObservableProperty] private bool _isDeleteConfirmationPending;
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private string _newExerciseTitle = "";
    [ObservableProperty] private string _newExerciseDifficulty = "Beginner";
    [ObservableProperty] private string _newExerciseScenario = "";
    [ObservableProperty] private string _newExerciseQuestion = "";
    [ObservableProperty] private string _newOptionOne = "";
    [ObservableProperty] private string _newOptionOneFeedback = "";
    [ObservableProperty] private string _newOptionTwo = "";
    [ObservableProperty] private string _newOptionTwoFeedback = "";
    [ObservableProperty] private string _newOptionThree = "";
    [ObservableProperty] private string _newOptionThreeFeedback = "";
    [ObservableProperty] private string _newCorrectAnswer = "";
    [ObservableProperty] private string _newExerciseHint = "";
    [ObservableProperty] private string _newExerciseExplanation = "";

    // Designer and standalone callers can use default wiring; the app shell injects its shared client instead.
    public ExercisesPageViewModel(SettingsPageViewModel settings) : this(ApiClient.CreateDefault(), settings)
    {
    }

    // Progress is local learner state; exercise definitions themselves are fetched from the persistent API catalog.
    public ExercisesPageViewModel(
        ApiClient apiClient,
        SettingsPageViewModel settings,
        InfomationPageViewModel? tutorialHubViewModel = null,
        string? localDataDirectory = null)
    {
        _apiClient = apiClient;
        _settings = settings;
        _localDataDirectory = localDataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kryvnoq");
        TutorialHubViewModel = tutorialHubViewModel ?? new InfomationPageViewModel(apiClient);
        LoadProgress();
        TutorialHubViewModel.TutorialsUpdated += OnTutorialsUpdated;
        TutorialHubViewModel.PropertyChanged += OnTutorialHubPropertyChanged;
        settings.PropertyChanged += OnSettingsChanged;
        settings.ExerciseProgressResetRequested += (_, _) => ResetCompletedExercises();
        _ = LoadExercisesAsync();
    }

    partial void OnSelectedDifficultyChanged(string value) => RefreshExercises();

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
        OnPropertyChanged(nameof(CanDeleteExercise));
        RefreshPracticeExerciseChoices();
    }

    partial void OnSelectedModuleChanged(TrainingModule? value)
    {
        SelectedExercise = value?.Exercises.FirstOrDefault();
        OnPropertyChanged(nameof(HasSelectedModule));
        OnPropertyChanged(nameof(HasSelectedTutorial));
        OnPropertyChanged(nameof(HasSelectedModuleExercises));
        RefreshPracticeExerciseChoices();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (TutorialHubViewModel.TutorialSearchText != value)
            TutorialHubViewModel.TutorialSearchText = value;
        RefreshExercises();
    }

    partial void OnSelectedAnswerChanged(ExerciseOption? value) => OnPropertyChanged(nameof(CanCheckAnswer));
    partial void OnIsAnswerIncorrectChanged(bool value) => OnPropertyChanged(nameof(CanRetryAnswer));

    // Wrong answers remain retryable and show their own explanation; only the correct answer completes the exercise.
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
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
            OnPropertyChanged(nameof(CompletionText));
            OnPropertyChanged(nameof(CanCheckAnswer));
            RefreshExercises();
        }
        else
        {
            IsAnswerIncorrect = true;
            AnswerFeedback = SelectedAnswer?.Feedback ?? "Choose an answer to see its feedback.";
        }
    }

    // Re-shuffle on retry so a learner cannot rely on remembered answer positions.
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

    // Settings raises this command indirectly so progress reset is available from either page.
    [RelayCommand]
    private void ResetProgress() => ResetCompletedExercises();

    // Clear both persisted completion and visible attempt feedback to avoid showing stale success after a reset.
    public void ResetCompletedExercises()
    {
        _completedExerciseIds.Clear();
        SelectedAnswer = null;
        AnswerFeedback = "";
        IsAnswerIncorrect = false;
        ShuffleOptions(SelectedExercise);
        SaveProgress();
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
        OnPropertyChanged(nameof(CompletionText));
        OnPropertyChanged(nameof(CanCheckAnswer));
        OnPropertyChanged(nameof(CanRetryAnswer));
        ProgressMessage = "Exercise progress reset.";
    }

    public void OpenRelatedLearning(Ticket ticket)
    {
        _isRelatedLearningMode = true;
        _selectFirstRelatedModule = true;
        SearchText = "";
        SelectedDifficulty = "All";
        TutorialHubViewModel.ShowRelatedTutorials(ticket);
        RefreshExercises();
    }

    [RelayCommand]
    private void SelectPracticeExercise(string exerciseId)
    {
        if (SelectedModule?.Exercises.FirstOrDefault(exercise => exercise.Id == exerciseId) is { } exercise)
            SelectedExercise = exercise;
    }

    [RelayCommand]
    private void RequestDeleteSelected()
    {
        if (SelectedModule?.HasTutorial == true)
            TutorialHubViewModel.RequestDeleteTutorialCommand.Execute(null);
        else
            RequestDeleteExercise();
    }

    [RelayCommand]
    public async Task ImportTutorialsAsync(string filePath)
    {
        await TutorialHubViewModel.ImportTutorialsAsync(filePath);
    }

    [RelayCommand]
    private void BeginAddTutorial() => TutorialHubViewModel.BeginAddTutorialCommand.Execute(null);

    [RelayCommand]
    private void SelectModuleByTutorialId(int tutorialId)
    {
        if (TrainingModules.FirstOrDefault(module => module.Key == $"tutorial:{tutorialId}") is { } module)
            SelectedModule = module;
    }

    // Initialize every field when opening the form so values from a previous draft are never accidentally reused.
    [RelayCommand]
    private void BeginAddExercise()
    {
        NewExerciseTitle = "";
        NewExerciseDifficulty = DifficultyLevels.Contains(SelectedDifficulty, StringComparer.OrdinalIgnoreCase)
            ? SelectedDifficulty
            : "Beginner";
        NewExerciseScenario = "";
        NewExerciseQuestion = "";
        NewOptionOne = "";
        NewOptionOneFeedback = "";
        NewOptionTwo = "";
        NewOptionTwoFeedback = "";
        NewOptionThree = "";
        NewOptionThreeFeedback = "";
        NewCorrectAnswer = "";
        NewExerciseHint = "";
        NewExerciseExplanation = "";
        ErrorMessage = "";
        IsAddExerciseOpen = true;
    }

    [RelayCommand]
    private void CancelAddExercise() => IsAddExerciseOpen = false;

    // Require feedback for every option and exact text equality so the key cannot point at a nonexistent answer.
    [RelayCommand]
    private async Task SaveExerciseAsync()
    {
        var options = new[]
        {
            new ExerciseOption(NewOptionOne.Trim(), NewOptionOneFeedback.Trim()),
            new ExerciseOption(NewOptionTwo.Trim(), NewOptionTwoFeedback.Trim()),
            new ExerciseOption(NewOptionThree.Trim(), NewOptionThreeFeedback.Trim())
        }.Where(option => !string.IsNullOrWhiteSpace(option.Text)).ToArray();

        if (string.IsNullOrWhiteSpace(NewExerciseTitle) || string.IsNullOrWhiteSpace(NewExerciseScenario) ||
            string.IsNullOrWhiteSpace(NewExerciseQuestion) || string.IsNullOrWhiteSpace(NewCorrectAnswer) ||
            string.IsNullOrWhiteSpace(NewExerciseExplanation) || options.Length < 2 ||
            options.Any(option => string.IsNullOrWhiteSpace(option.Feedback)) ||
            !options.Any(option => string.Equals(option.Text, NewCorrectAnswer.Trim(), StringComparison.Ordinal)))
        {
            ErrorMessage = "Complete the title, scenario, question, explanation, at least two options with feedback, and choose a correct answer that exactly matches one option.";
            return;
        }

        IsManagementBusy = true;
        ErrorMessage = "";
        try
        {
            var exercise = new ExerciseDefinition(
                Guid.NewGuid().ToString("N"),
                NewExerciseTitle.Trim(),
                NewExerciseDifficulty,
                NewExerciseScenario.Trim(),
                NewExerciseQuestion.Trim(),
                options,
                NewCorrectAnswer.Trim(),
                NewExerciseHint.Trim(),
                NewExerciseExplanation.Trim());
            await _apiClient.CreateExerciseAsync(exercise);
            IsAddExerciseOpen = false;
            await LoadExercisesAsync();
            ProgressMessage = "Exercise added.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not add exercise: {ex.Message}";
        }
        finally
        {
            IsManagementBusy = false;
        }
    }

    // Separate request and confirm commands so selecting an item can never immediately delete it.
    [RelayCommand]
    private void RequestDeleteExercise()
    {
        if (SelectedExercise is not null)
            IsDeleteConfirmationPending = true;
    }

    [RelayCommand]
    private void CancelDeleteExercise() => IsDeleteConfirmationPending = false;

    // Remove its local completion marker only after the API confirms deletion; failed requests preserve learner state.
    [RelayCommand]
    private async Task ConfirmDeleteExerciseAsync()
    {
        if (SelectedExercise is not { } exercise)
            return;

        IsManagementBusy = true;
        ErrorMessage = "";
        try
        {
            await _apiClient.DeleteExerciseAsync(exercise.Id);
            _completedExerciseIds.Remove(exercise.Id);
            SaveProgress();
            IsDeleteConfirmationPending = false;
            SelectedExercise = null;
            await LoadExercisesAsync();
            ProgressMessage = "Exercise deleted.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not delete exercise: {ex.Message}";
        }
        finally
        {
            IsManagementBusy = false;
        }
    }

    // Keep the existing list on failure; a successful import is followed by a fresh API read for canonical content.
    public async Task ImportExercisesAsync(string filePath)
    {
        IsManagementBusy = true;
        ErrorMessage = "";
        ProgressMessage = "Importing exercises...";
        try
        {
            var imported = await _apiClient.ImportExercisesAsync(filePath);
            await LoadExercisesAsync();
            ProgressMessage = $"Imported {imported} exercises.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not import exercises: {ex.Message}";
            ProgressMessage = "";
        }
        finally
        {
            IsManagementBusy = false;
        }
    }

    // Use the server template so option-feedback and required-field rules stay aligned.
    public Task<byte[]> DownloadExerciseImportTemplateAsync() => _apiClient.DownloadExerciseImportTemplateAsync();

    private async Task LoadExercisesAsync()
    {
        var request = new CancellationTokenSource();
        // Replacing and cancelling the previous fetch prevents slow responses from overwriting newer exercise state.
        var previousRequest = Interlocked.Exchange(ref _exerciseLoadCancellation, request);
        previousRequest?.Cancel();
        IsLoading = true;
        ErrorMessage = "";
        try
        {
            var exercises = await _apiClient.GetExercisesAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Volatile.Read(ref _exerciseLoadCancellation), request))
                return;

            _allExercises = exercises;
            _completedExerciseIds.IntersectWith(_allExercises.Select(exercise => exercise.Id));
            RefreshExercises();
            OnPropertyChanged(nameof(ProgressText));
            OnPropertyChanged(nameof(ProgressPercent));
            ProgressMessage = $"Loaded {_allExercises.Count} exercises.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ReferenceEquals(Volatile.Read(ref _exerciseLoadCancellation), request))
        {
            _allExercises = [];
            RefreshExercises();
            ErrorMessage = $"Could not load exercises: {ex.Message}";
            ProgressMessage = "";
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _exerciseLoadCancellation, null, request), request))
                IsLoading = false;
            request.Dispose();
        }
    }

    private void ShuffleOptions(ExerciseDefinition? exercise)
    {
        AttemptOptions.Clear();
        if (exercise is null)
            return;

        // Fisher-Yates gives each option position a fair chance; the correct answer is matched by text, not a fixed index.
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
            // If randomness repeats the prior correct position, swap it to avoid a predictable answer slot across retries.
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
        var filteredExercises = _allExercises
            .Where(MatchesSelectedDifficulty)
            .ToList();

        Exercises.Clear();
        foreach (var exercise in filteredExercises)
            Exercises.Add(exercise);

        var previousModuleKey = SelectedModule?.Key;
        var modules = BuildTrainingModules(filteredExercises);
        TrainingModules.Clear();
        foreach (var module in modules)
            TrainingModules.Add(module);

        var target = _selectFirstRelatedModule
            ? TrainingModules.FirstOrDefault(module => module.HasTutorial)
            : previousModuleKey is null ? null : TrainingModules.FirstOrDefault(module => module.Key == previousModuleKey);
        _selectFirstRelatedModule = false;
        SelectedModule = target ?? TrainingModules.FirstOrDefault();
        if (previousId is not null && SelectedModule?.Exercises.FirstOrDefault(exercise => exercise.Id == previousId) is { } previousExercise)
            SelectedExercise = previousExercise;

        OnPropertyChanged(nameof(IsExercisesEmpty));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressPercent));
        RefreshPracticeExerciseChoices();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsPageViewModel.ShowHints))
            OnPropertyChanged(nameof(ShowHints));
    }

    private bool MatchesSelectedDifficulty(ExerciseDefinition exercise) =>
        SelectedDifficulty == "All" || string.Equals(exercise.Difficulty, SelectedDifficulty, StringComparison.OrdinalIgnoreCase);

    private List<TrainingModule> BuildTrainingModules(IReadOnlyList<ExerciseDefinition> visibleExercises)
    {
        var modules = new List<TrainingModule>();
        var tutorials = TutorialHubViewModel.Tutorials.ToList();
        var matchedTutorialIds = tutorials.Select(tutorial => tutorial.Id).ToHashSet();

        foreach (var tutorial in tutorials)
        {
            var linkedExercises = visibleExercises
                .Where(exercise => exercise.TutorialId == tutorial.Id)
                .OrderBy(exercise => exercise.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var hasAnyLinkedExercise = _allExercises.Any(exercise => exercise.TutorialId == tutorial.Id);
            if (hasAnyLinkedExercise && linkedExercises.Count == 0)
                continue;

            if (!MatchesSearch(tutorial.Title, tutorial.Description, tutorial.StepByStepInstructions, tutorial.RelationalTags,
                    string.Join(' ', linkedExercises.SelectMany(GetExerciseSearchFields))))
                continue;

            var difficulty = linkedExercises.Count == 0
                ? "Guide"
                : linkedExercises.Select(exercise => exercise.Difficulty).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
                    ? linkedExercises[0].Difficulty
                    : "Mixed";
            modules.Add(new TrainingModule(
                $"tutorial:{tutorial.Id}",
                tutorial.Title ?? "Untitled tutorial",
                difficulty,
                tutorial.Title,
                tutorial.Description,
                tutorial.StepByStepInstructions,
                _isRelatedLearningMode ? tutorial.MatchType : null,
                _isRelatedLearningMode ? tutorial.MatchReason : null,
                linkedExercises,
                linkedExercises.Count > 0 && linkedExercises.All(exercise => _completedExerciseIds.Contains(exercise.Id))));
        }

        foreach (var exercise in visibleExercises.Where(exercise => exercise.TutorialId is null || !matchedTutorialIds.Contains(exercise.TutorialId.Value)))
        {
            if (!MatchesSearch(GetExerciseSearchFields(exercise)))
                continue;

            modules.Add(new TrainingModule(
                $"exercise:{exercise.Id}", exercise.Title, exercise.Difficulty,
                null, null, null, null, null, [exercise], _completedExerciseIds.Contains(exercise.Id)));
        }

        return modules;
    }

    private bool MatchesSearch(params string?[] values)
    {
        if (string.IsNullOrWhiteSpace(SearchText))
            return true;

        return values.Any(value => value?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static string?[] GetExerciseSearchFields(ExerciseDefinition exercise) =>
    [exercise.Title, exercise.Difficulty, exercise.Scenario, exercise.Question, exercise.Hint,
        exercise.Explanation, exercise.CorrectAnswer, exercise.RelatedTutorialTitle,
        string.Join(' ', exercise.Options.Select(option => $"{option.Text} {option.Feedback}"))];

    private void RefreshPracticeExerciseChoices()
    {
        PracticeExerciseChoices.Clear();
        if (SelectedModule is null)
            return;

        foreach (var exercise in SelectedModule.Exercises)
        {
            PracticeExerciseChoices.Add(new PracticeExerciseChoice(
                exercise.Id,
                exercise.Title,
                exercise.Id == SelectedExercise?.Id,
                SelectPracticeExerciseCommand));
        }
    }

    private void OnTutorialsUpdated(object? sender, EventArgs e) => RefreshExercises();

    private void OnTutorialHubPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InfomationPageViewModel.TutorialStatusMessage) or
            nameof(InfomationPageViewModel.TutorialErrorMessage) or
            nameof(InfomationPageViewModel.IsTutorialManagementBusy) or
            nameof(InfomationPageViewModel.TutorialMatchNotice) or
            nameof(InfomationPageViewModel.HasTutorialMatchNotice))
        {
            OnPropertyChanged(nameof(TutorialManagementStatus));
            OnPropertyChanged(nameof(TutorialManagementError));
            OnPropertyChanged(nameof(IsTutorialManagementBusy));
            OnPropertyChanged(nameof(HasTutorialMatchNotice));
        }
    }

    private void LoadProgress()
    {
        try
        {
            var path = GetProgressPath();
            if (!File.Exists(path))
                return;

            var savedIds = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [];
            foreach (var id in savedIds.Where(id => !string.IsNullOrWhiteSpace(id)))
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

    private string GetProgressPath() => Path.Combine(_localDataDirectory, "exercise-progress.json");
}
