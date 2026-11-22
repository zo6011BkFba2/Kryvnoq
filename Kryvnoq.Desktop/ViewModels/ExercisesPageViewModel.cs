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
    public InfomationPageViewModel TutorialCatalog { get; }
    private readonly HashSet<string> _completedExerciseIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _previousCorrectOptionIndexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _previousAttemptOrders = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<int, ApiClient.TutorialDto> _relatedTutorialMatches = [];
    private int? _relatedTutorialId;
    private List<ExerciseDefinition> _allExercises = [];
    private bool _isRelatedLearningMode;
    private CancellationTokenSource? _exerciseLoadCancellation;
    private int? _editingTutorialId;
    private string? _editingExerciseId;

    // Reuse Settings choices so a new exercise and the active list cannot drift to different difficulty vocabularies.
    public List<string> DifficultyLevels => _settings.Difficulty;
    public List<string> DifficultyFilters { get; } = ["All", "Beginner", "Intermediate", "Advanced", "Mixed"];
    // This is the visible subset; _allExercises retains the API response for quick local difficulty changes.
    public ObservableCollection<ExerciseDefinition> Exercises { get; } = [];
    public ObservableCollection<TrainingModule> TrainingModules { get; } = [];
    public ObservableCollection<PracticeExerciseChoice> PracticeExerciseChoices { get; } = [];
    public IReadOnlyList<TutorialContentSection> TutorialSections { get; private set; } = [];
    // Correctness is checked by answer text, so reordering never couples learning logic to a display index.
    public ObservableCollection<AttemptOption> AttemptOptions { get; } = [];
    public ObservableCollection<string> ExerciseTypes { get; } = ["SingleChoice", "MultiSelect", "OrderedSteps", "ArtifactAnalysis"];
    public bool IsExercisesEmpty => TrainingModules.Count == 0;
    public string ProgressText => $"{_completedExerciseIds.Count} of {_allExercises.Count} exercises completed";
    public string ModuleCountText => $"{TrainingModules.Count} modules";
    public bool HasActiveModuleFilters => !string.IsNullOrWhiteSpace(SearchText) || SelectedDifficulty != "All";
    public string ExerciseTypeTooltip => SelectedExercise?.ExerciseType switch
    {
        "MultiSelect" => "Multi-select: choose every option supported by the evidence; partial sets are not complete.",
        "OrderedSteps" => "Ordered steps: arrange the response actions into a safe, evidence-led sequence.",
        "ArtifactAnalysis" => "Artifact analysis: inspect the sanitized log or technical evidence before choosing an interpretation.",
        _ => "Single choice: select the one safest or most accurate analyst action."
    };
    public string SelectedDifficultyTooltip => SelectedExercise?.Difficulty switch
    {
        "Beginner" => "Beginner: introductory concepts and guided analyst decisions.",
        "Intermediate" => "Intermediate: apply established analysis techniques to realistic scenarios.",
        "Advanced" => "Advanced: handle complex evidence and higher-impact response decisions.",
        _ => "Exercise difficulty indicates the expected depth of analysis."
    };
    public double ProgressPercent => _allExercises.Count == 0 ? 0 : (double)_completedExerciseIds.Count / _allExercises.Count * 100;
    public bool ShowHints => _settings.ShowHints;
    public string HintText => SelectedExercise?.Hint ?? string.Empty;
    public bool HasSelectedExercise => SelectedExercise is not null;
    public bool IsSelectedExerciseCompleted => SelectedExercise is not null && _completedExerciseIds.Contains(SelectedExercise.Id);
    public bool CanCheckAnswer => SelectedExercise is not null && !IsSelectedExerciseCompleted &&
        (SelectedExercise.ExerciseType == "MultiSelect"
            ? AttemptOptions.Any(option => option.IsSelected)
            : SelectedExercise.ExerciseType == "OrderedSteps" || SelectedAnswer is not null);
    public bool CanRetryAnswer => IsAnswerIncorrect && !IsSelectedExerciseCompleted;
    public string CompletionText => IsSelectedExerciseCompleted ? "Completed" : "Not completed";
    public bool HasAnswerFeedback => !string.IsNullOrWhiteSpace(AnswerFeedback);
    public bool HasGeneratorError => !string.IsNullOrWhiteSpace(GeneratorErrorMessage);
    public bool IsNewArtifactAnalysis => NewExerciseType == "ArtifactAnalysis";
    public bool CanDeleteExercise => SelectedExercise is not null;
    public bool HasSelectedModule => SelectedModule is not null;
    public bool HasSelectedTutorial => SelectedModule?.HasTutorial == true;
    public bool HasSelectedModuleExercises => SelectedModule?.HasExercises == true;
    public bool IsMultiSelect => SelectedExercise?.ExerciseType == "MultiSelect";
    public bool IsOrderedSteps => SelectedExercise?.ExerciseType == "OrderedSteps";
    public bool HasArtifactContent => !string.IsNullOrWhiteSpace(SelectedExercise?.ArtifactContent);
    public bool IsSingleChoiceOrArtifact => SelectedExercise?.ExerciseType is "SingleChoice" or "ArtifactAnalysis";
    public string ExerciseTypeLabel => SelectedExercise?.ExerciseType switch
    {
        "MultiSelect" => "Multi-select",
        "OrderedSteps" => "Ordered steps",
        "ArtifactAnalysis" => "Artifact analysis",
        _ => "Single choice"
    };
    public string MasteryPercentText => $"{ProgressPercent:0}%";
    public bool CanEditSelectedModule => SelectedModule is not null;
    public string ModuleEditorTitle => IsEditingModule ? "Edit training module" : "Add training module";
    public string ModuleSortButtonText => SortModulesAscending ? "Title ↑" : "Title ↓";
    public string ModuleSortAccessibilityText => SortModulesAscending
        ? "Training modules sorted A to Z; activate to sort Z to A"
        : "Training modules sorted Z to A; activate to sort A to Z";
    public bool HasTutorialMatchNotice => TutorialCatalog.HasTutorialMatchNotice;
    public string TutorialManagementStatus => TutorialCatalog.TutorialStatusMessage;
    public string TutorialManagementError => TutorialCatalog.TutorialErrorMessage;
    public bool HasTutorialManagementStatus => !string.IsNullOrWhiteSpace(TutorialManagementStatus);
    public bool HasTutorialManagementError => !string.IsNullOrWhiteSpace(TutorialManagementError);
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasModuleStatusContent =>
        !string.IsNullOrWhiteSpace(TutorialManagementStatus) ||
        !string.IsNullOrWhiteSpace(TutorialManagementError) ||
        !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsTutorialManagementBusy => TutorialCatalog.IsTutorialManagementBusy;

    [ObservableProperty]
    private string _selectedDifficulty = "All";

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private TrainingModule? _selectedModule;

    [ObservableProperty]
    private ExerciseDefinition? _selectedExercise;

    [ObservableProperty]
    private AttemptOption? _selectedAnswer;

    [ObservableProperty]
    private bool _sortModulesAscending = true;

    [ObservableProperty]
    private bool _isModuleEditorOpen;

    [ObservableProperty]
    private bool _isEditingModule;

    [ObservableProperty]
    private bool _includeGuide = true;

    [ObservableProperty]
    private bool _includePractice = true;

    [ObservableProperty]
    private string _moduleTags = "";

    [ObservableProperty]
    private string _moduleSummary = "";

    [ObservableProperty]
    private string _moduleReferenceSteps = "";

    [ObservableProperty]
    private string _answerFeedback = "";

    [ObservableProperty]
    private string _progressMessage = "";

    [ObservableProperty]
    private bool _isAnswerIncorrect;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isManagementBusy;
    [ObservableProperty] private bool _isDeleteConfirmationPending;
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private string _newExerciseTitle = "";
    [ObservableProperty] private string _newExerciseDifficulty = "Beginner";
    [ObservableProperty] private string _newExerciseType = "SingleChoice";
    [ObservableProperty] private string _newArtifactContent = "";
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
    [ObservableProperty] private bool _isGeneratorOpen;
    [ObservableProperty] private string _generatorTopic = "";
    [ObservableProperty] private string _generatorDifficulty = "Intermediate";
    [ObservableProperty] private bool _isGeneratingModule;
    [ObservableProperty] private string _generatorErrorMessage = "";

    public bool CanGenerateModule => !IsGeneratingModule && !string.IsNullOrWhiteSpace(GeneratorTopic);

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
        TutorialCatalog = tutorialHubViewModel ?? new InfomationPageViewModel(apiClient);
        LoadProgress();
        TutorialCatalog.TutorialsUpdated += OnTutorialsUpdated;
        TutorialCatalog.PropertyChanged += OnTutorialHubPropertyChanged;
        settings.PropertyChanged += OnSettingsChanged;
        settings.ExerciseProgressResetRequested += (_, _) => ResetCompletedExercises();
        _ = LoadExercisesAsync();
    }

    partial void OnSelectedDifficultyChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveModuleFilters));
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
        OnPropertyChanged(nameof(CanDeleteExercise));
        OnPropertyChanged(nameof(IsMultiSelect));
        OnPropertyChanged(nameof(IsOrderedSteps));
        OnPropertyChanged(nameof(HasArtifactContent));
        OnPropertyChanged(nameof(IsSingleChoiceOrArtifact));
        OnPropertyChanged(nameof(ExerciseTypeLabel));
        OnPropertyChanged(nameof(ExerciseTypeTooltip));
        OnPropertyChanged(nameof(SelectedDifficultyTooltip));
        RefreshPracticeExerciseChoices();
    }

    partial void OnSelectedModuleChanged(TrainingModule? value)
    {
        SelectedExercise = value?.Exercises.FirstOrDefault();
        TutorialSections = TutorialContentFormatter.Parse(value?.TutorialInstructions);
        OnPropertyChanged(nameof(TutorialSections));
        OnPropertyChanged(nameof(HasSelectedModule));
        OnPropertyChanged(nameof(HasSelectedTutorial));
        OnPropertyChanged(nameof(HasSelectedModuleExercises));
        OnPropertyChanged(nameof(CanEditSelectedModule));
        RefreshPracticeExerciseChoices();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveModuleFilters));
        RefreshExercises();
    }

    public async Task ReloadContentAsync()
    {
        await TutorialCatalog.RefreshAllTutorialsAsync();
        await LoadExercisesAsync();
    }

    public async Task ReloadAndSelectModuleAsync(int tutorialId)
    {
        _isRelatedLearningMode = false;
        await TutorialCatalog.RefreshAllTutorialsAsync();
        await LoadExercisesAsync();
        SelectModuleByTutorialId(tutorialId);
    }

    partial void OnSortModulesAscendingChanged(bool value)
    {
        OnPropertyChanged(nameof(ModuleSortButtonText));
        RefreshExercises();
    }

    partial void OnIsEditingModuleChanged(bool value) => OnPropertyChanged(nameof(ModuleEditorTitle));

    partial void OnSelectedAnswerChanged(AttemptOption? value) => OnPropertyChanged(nameof(CanCheckAnswer));
    partial void OnIsAnswerIncorrectChanged(bool value) => OnPropertyChanged(nameof(CanRetryAnswer));
    partial void OnGeneratorTopicChanged(string value) => OnPropertyChanged(nameof(CanGenerateModule));
    partial void OnIsGeneratingModuleChanged(bool value) => OnPropertyChanged(nameof(CanGenerateModule));

    // Wrong answers remain retryable and show their own explanation; only the correct answer completes the exercise.
    [RelayCommand]
    private void CheckAnswer()
    {
        if (!CanCheckAnswer || SelectedExercise is not { } exercise)
            return;

        var correctAnswers = exercise.CorrectAnswer.Split(" || ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var isCorrect = exercise.ExerciseType switch
        {
            "MultiSelect" => AttemptOptions.Where(option => option.IsSelected).Select(option => option.Text)
                .ToHashSet(StringComparer.Ordinal).SetEquals(correctAnswers),
            "OrderedSteps" => AttemptOptions.Select(option => option.Text).SequenceEqual(correctAnswers, StringComparer.Ordinal),
            _ => SelectedAnswer is not null && string.Equals(SelectedAnswer.Text, exercise.CorrectAnswer, StringComparison.Ordinal)
        };
        if (isCorrect)
        {
            IsAnswerIncorrect = false;
            _completedExerciseIds.Add(exercise.Id);
            AnswerFeedback = FormatAnswerFeedback(exercise, true, correctAnswers);
            SaveProgress();
            OnPropertyChanged(nameof(ProgressText));
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(MasteryPercentText));
            OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
            OnPropertyChanged(nameof(CompletionText));
            OnPropertyChanged(nameof(CanCheckAnswer));
            RefreshExercises();
        }
        else
        {
            IsAnswerIncorrect = true;
            AnswerFeedback = FormatAnswerFeedback(exercise, false, correctAnswers);
        }
    }

    private string FormatAnswerFeedback(ExerciseDefinition exercise, bool isCorrect, IReadOnlyCollection<string> correctAnswers)
    {
        var lines = AttemptOptions.Select(option =>
        {
            var isExpected = correctAnswers.Contains(option.Text, StringComparer.Ordinal);
            var marker = isExpected ? "Expected" : "Not expected";
            return $"{marker}: {option.Text} — {option.Feedback}";
        });
        var outcome = isCorrect ? "Correct." : "Not quite. Review each choice and try again.";
        return $"{outcome} {exercise.Explanation}{Environment.NewLine}{string.Join(Environment.NewLine, lines)}";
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

    [RelayCommand]
    private void MoveStepUp(AttemptOption? option)
    {
        var index = option is null ? -1 : AttemptOptions.IndexOf(option);
        if (index > 0)
        {
            AttemptOptions.Move(index, index - 1);
            UpdateStepNumbers();
        }
    }

    [RelayCommand]
    private void MoveStepDown(AttemptOption? option)
    {
        var index = option is null ? -1 : AttemptOptions.IndexOf(option);
        if (index >= 0 && index < AttemptOptions.Count - 1)
        {
            AttemptOptions.Move(index, index + 1);
            UpdateStepNumbers();
        }
    }

    [RelayCommand]
    private void ToggleAiGenerator() => IsGeneratorOpen = !IsGeneratorOpen;

    [RelayCommand]
    private async Task GenerateModuleWithAiAsync()
    {
        if (!CanGenerateModule)
            return;

        IsGeneratingModule = true;
        GeneratorErrorMessage = "";
        try
        {
            var tutorialId = await _apiClient.GenerateTrainingModuleAsync(GeneratorTopic.Trim(), GeneratorDifficulty);
            await TutorialCatalog.RefreshAllTutorialsAsync();
            await LoadExercisesAsync();
            SelectModuleByTutorialId(tutorialId);
            GeneratorTopic = "";
            IsGeneratorOpen = false;
            ProgressMessage = "AI training module generated and saved.";
        }
        catch (Exception ex)
        {
            GeneratorErrorMessage = $"Could not generate module: {ex.Message}";
        }
        finally
        {
            IsGeneratingModule = false;
            OnPropertyChanged(nameof(CanGenerateModule));
        }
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
        OnPropertyChanged(nameof(MasteryPercentText));
        OnPropertyChanged(nameof(IsSelectedExerciseCompleted));
        OnPropertyChanged(nameof(CompletionText));
        OnPropertyChanged(nameof(CanCheckAnswer));
        OnPropertyChanged(nameof(CanRetryAnswer));
        ProgressMessage = "Exercise progress reset.";
    }

    public async Task OpenRelatedLearningAsync(Ticket ticket)
    {
        _isRelatedLearningMode = true;
        SearchText = "";
        SelectedDifficulty = "All";
        ErrorMessage = "";
        _relatedTutorialMatches = [];
        _relatedTutorialId = null;

        try
        {
            var category = InfomationPageViewModel.InferOwaspCategory(ticket.Title, ticket.Description, ticket.PluginName);
            var matchResult = await _apiClient.GetTutorialsAsync(tag: category, cve: ticket.Cve ?? "");
            _relatedTutorialMatches = matchResult.Tutorials
                .GroupBy(tutorial => tutorial.Id)
                .ToDictionary(group => group.Key, group => group.First());
            _relatedTutorialId = matchResult.Tutorials
                .OrderBy(tutorial => tutorial.MatchType == "Direct CVE Match" ? 0 :
                    tutorial.MatchType == "Category Match" ? 1 : 2)
                .Select(tutorial => (int?)tutorial.Id)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not identify related learning: {ex.Message}";
        }

        await TutorialCatalog.RefreshAllTutorialsAsync();
        RefreshExercises();
    }

    [RelayCommand]
    private void ClearModuleFilters()
    {
        SearchText = "";
        SelectedDifficulty = "All";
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
        if (SelectedModule is not null)
            IsDeleteConfirmationPending = true;
    }

    [RelayCommand]
    public async Task ImportTutorialsAsync(string filePath)
    {
        await TutorialCatalog.ImportTutorialsAsync(filePath);
    }

    public async Task ImportTrainingModuleContentAsync(string filePath)
    {
        ErrorMessage = "";
        try
        {
            var content = await File.ReadAllTextAsync(filePath);
            if (IsTutorialContent(content, Path.GetExtension(filePath)))
                await TutorialCatalog.ImportTutorialsAsync(filePath);
            else
                await ImportExercisesAsync(filePath);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not identify or import the module content: {ex.Message}";
        }
    }

    private static bool IsTutorialContent(string content, string extension)
    {
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            using var document = JsonDocument.Parse(content);
            var items = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToArray()
                : [];
            if (items.Length == 0 || items[0].ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The selected JSON file has no recognizable training content.");

            var properties = items[0].EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (properties.Contains("StepByStepInstructions") || properties.Contains("RelationalTags"))
                return true;
            if (properties.Contains("Scenario") || properties.Contains("Options") || properties.Contains("CorrectAnswer"))
                return false;
            throw new InvalidDataException("The JSON file is not a tutorial or exercise content pack.");
        }

        if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var headers = content.Split(["\r\n", "\n"], StringSplitOptions.None)[0]
                .Split(',')
                .Select(header => header.Trim().Trim('"'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (headers.Contains("StepByStepInstructions") || headers.Contains("RelationalTags"))
                return true;
            if (headers.Contains("Scenario") || headers.Contains("CorrectAnswer"))
                return false;
            throw new InvalidDataException("The CSV header is not a tutorial or exercise content template.");
        }

        throw new InvalidDataException("Training content must be a .json or .csv file.");
    }

    [RelayCommand]
    private void ToggleModuleSort() => SortModulesAscending = !SortModulesAscending;

    [RelayCommand]
    private void BeginAddModule()
    {
        _editingTutorialId = null;
        _editingExerciseId = null;
        IsEditingModule = false;
        IncludeGuide = true;
        IncludePractice = true;
        NewExerciseTitle = "";
        ModuleTags = "";
        ModuleSummary = "";
        ModuleReferenceSteps = "";
        NewExerciseDifficulty = DifficultyLevels.Contains(SelectedDifficulty, StringComparer.OrdinalIgnoreCase)
            ? SelectedDifficulty
            : "Beginner";
        ClearExerciseEditorFields();
        ErrorMessage = "";
        IsModuleEditorOpen = true;
    }

    [RelayCommand]
    private void EditSelectedModule()
    {
        if (SelectedModule is not { } module)
            return;

        _editingTutorialId = module.TutorialId;
        _editingExerciseId = SelectedExercise?.Id;
        IsEditingModule = true;
        IncludeGuide = module.HasTutorial;
        IncludePractice = SelectedExercise is not null;
        NewExerciseTitle = module.Title;
        ModuleTags = TutorialCatalog.Tutorials.FirstOrDefault(item => item.Id == module.TutorialId)?.RelationalTags ?? "";
        ModuleSummary = module.TutorialSummary ?? "";
        ModuleReferenceSteps = module.TutorialInstructions ?? "";
        NewExerciseDifficulty = SelectedExercise?.Difficulty ?? DifficultyLevels[0];
        NewExerciseType = SelectedExercise?.ExerciseType ?? "SingleChoice";
        NewArtifactContent = SelectedExercise?.ArtifactContent ?? "";
        NewExerciseScenario = SelectedExercise?.Scenario ?? "";
        NewExerciseQuestion = SelectedExercise?.Question ?? "";
        NewOptionOne = SelectedExercise?.Options.ElementAtOrDefault(0)?.Text ?? "";
        NewOptionOneFeedback = SelectedExercise?.Options.ElementAtOrDefault(0)?.Feedback ?? "";
        NewOptionTwo = SelectedExercise?.Options.ElementAtOrDefault(1)?.Text ?? "";
        NewOptionTwoFeedback = SelectedExercise?.Options.ElementAtOrDefault(1)?.Feedback ?? "";
        NewOptionThree = SelectedExercise?.Options.ElementAtOrDefault(2)?.Text ?? "";
        NewOptionThreeFeedback = SelectedExercise?.Options.ElementAtOrDefault(2)?.Feedback ?? "";
        NewCorrectAnswer = SelectedExercise?.CorrectAnswer ?? "";
        NewExerciseHint = SelectedExercise?.Hint ?? "";
        NewExerciseExplanation = SelectedExercise?.Explanation ?? "";
        ErrorMessage = "";
        IsModuleEditorOpen = true;
    }

    [RelayCommand]
    private void CancelModuleEditor() => IsModuleEditorOpen = false;

    [RelayCommand]
    private void SelectModuleByTutorialId(int tutorialId)
    {
        if (TrainingModules.FirstOrDefault(module => module.Key == $"tutorial:{tutorialId}") is { } module)
            SelectedModule = module;
    }

    private void ClearExerciseEditorFields()
    {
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
        NewExerciseType = "SingleChoice";
        NewArtifactContent = "";
    }

    [RelayCommand]
    private async Task SaveModuleAsync()
    {
        var options = new[]
        {
            new ExerciseOption(NewOptionOne.Trim(), NewOptionOneFeedback.Trim()),
            new ExerciseOption(NewOptionTwo.Trim(), NewOptionTwoFeedback.Trim()),
            new ExerciseOption(NewOptionThree.Trim(), NewOptionThreeFeedback.Trim())
        }.Where(option => !string.IsNullOrWhiteSpace(option.Text)).ToArray();

        if (string.IsNullOrWhiteSpace(NewExerciseTitle) || (!IncludeGuide && !IncludePractice))
        {
            ErrorMessage = "Enter a module title and include a guide, a practice exercise, or both.";
            return;
        }

        if (IncludePractice && (string.IsNullOrWhiteSpace(NewExerciseScenario) ||
            string.IsNullOrWhiteSpace(NewExerciseQuestion) || string.IsNullOrWhiteSpace(NewCorrectAnswer) ||
            string.IsNullOrWhiteSpace(NewExerciseExplanation) || options.Length < 2 ||
            options.Any(option => string.IsNullOrWhiteSpace(option.Feedback)) ||
            !options.Any(option => string.Equals(option.Text, NewCorrectAnswer.Trim(), StringComparison.Ordinal))))
        {
            ErrorMessage = "Practice modules need a scenario, question, explanation, two answer options with feedback, and a correct answer matching an option exactly.";
            return;
        }

        IsManagementBusy = true;
        ErrorMessage = "";
        var operation = IsEditingModule ? "update" : "create";
        try
        {
            var tutorialId = _editingTutorialId;
            if (IncludeGuide)
            {
                var tutorialRequest = new ApiClient.TutorialContentRequest
                {
                    Title = NewExerciseTitle.Trim(),
                    Description = ModuleSummary.Trim(),
                    StepByStepInstructions = ModuleReferenceSteps.Trim(),
                    RelationalTags = ModuleTags.Trim()
                };
                if (tutorialId is int existingTutorialId)
                    await _apiClient.UpdateTutorialAsync(existingTutorialId, tutorialRequest);
                else
                    tutorialId = await _apiClient.CreateTutorialAsync(tutorialRequest);
            }

            if (IncludePractice)
            {
                var exerciseRequest = new ApiClient.ExerciseContentRequest
                {
                    Id = _editingExerciseId ?? Guid.NewGuid().ToString("N"),
                    Title = NewExerciseTitle.Trim(),
                    Difficulty = NewExerciseDifficulty,
                    Scenario = NewExerciseScenario.Trim(),
                    Question = NewExerciseQuestion.Trim(),
                    Options = options,
                    CorrectAnswer = NewCorrectAnswer.Trim(),
                    Hint = NewExerciseHint.Trim(),
                    Explanation = NewExerciseExplanation.Trim(),
                    ExerciseType = NewExerciseType,
                    ArtifactContent = string.IsNullOrWhiteSpace(NewArtifactContent) ? null : NewArtifactContent.Trim(),
                    TutorialId = IncludeGuide ? tutorialId : null
                };
                if (_editingExerciseId is { } existingExerciseId)
                    await _apiClient.UpdateExerciseAsync(existingExerciseId, exerciseRequest);
                else
                    await _apiClient.CreateExerciseAsync(exerciseRequest);
            }
            else if (_editingExerciseId is { } removedExerciseId)
            {
                await _apiClient.DeleteExerciseAsync(removedExerciseId);
                _completedExerciseIds.Remove(removedExerciseId);
            }

            if (!IncludeGuide && _editingTutorialId is int removedTutorialId)
                await _apiClient.DeleteTutorialAsync(removedTutorialId);

            IsModuleEditorOpen = false;
            IsDeleteConfirmationPending = false;
            await TutorialCatalog.RefreshAllTutorialsAsync();
            await LoadExercisesAsync();
            SaveProgress();
            ProgressMessage = $"Training module {operation}d.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not {operation} training module: {ex.Message}";
        }
        finally
        {
            IsManagementBusy = false;
        }
    }

    [RelayCommand]
    private void CancelDeleteSelected() => IsDeleteConfirmationPending = false;

    [RelayCommand]
    private async Task ConfirmDeleteSelectedAsync()
    {
        if (SelectedModule is not { } module)
            return;

        IsManagementBusy = true;
        ErrorMessage = "";
        try
        {
            if (module.TutorialId is int tutorialId)
            {
                await _apiClient.DeleteTrainingModuleAsync(tutorialId);
                foreach (var exercise in module.Exercises)
                    _completedExerciseIds.Remove(exercise.Id);
            }
            else if (SelectedExercise is { } exercise)
            {
                await _apiClient.DeleteExerciseAsync(exercise.Id);
                _completedExerciseIds.Remove(exercise.Id);
            }

            IsDeleteConfirmationPending = false;
            await TutorialCatalog.RefreshAllTutorialsAsync();
            await LoadExercisesAsync();
            SaveProgress();
            ProgressMessage = "Training module deleted.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not delete training module: {ex.Message}";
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

    public Task<byte[]> ExportExercisesAsync(string format) => _apiClient.ExportExercisesAsync(format);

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
            OnPropertyChanged(nameof(MasteryPercentText));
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
        foreach (var option in AttemptOptions)
            option.PropertyChanged -= OnAttemptOptionChanged;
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

        var correctIndex = exercise.ExerciseType is "SingleChoice" or "ArtifactAnalysis"
            ? shuffledOptions.FindIndex(option => string.Equals(option.Text, exercise.CorrectAnswer, StringComparison.Ordinal))
            : -1;
        if (correctIndex >= 0 && _previousCorrectOptionIndexes.TryGetValue(exercise.Id, out var previousIndex) &&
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

        var currentOrder = string.Join("\u001f", shuffledOptions.Select(option => option.Text));
        if (_previousAttemptOrders.TryGetValue(exercise.Id, out var previousOrder) &&
            string.Equals(currentOrder, previousOrder, StringComparison.Ordinal) && shuffledOptions.Count > 1)
        {
            shuffledOptions.Add(shuffledOptions[0]);
            shuffledOptions.RemoveAt(0);
            currentOrder = string.Join("\u001f", shuffledOptions.Select(option => option.Text));
            if (exercise.ExerciseType is "SingleChoice" or "ArtifactAnalysis")
                correctIndex = shuffledOptions.FindIndex(option => string.Equals(option.Text, exercise.CorrectAnswer, StringComparison.Ordinal));
        }

        foreach (var option in shuffledOptions)
        {
            var attemptOption = new AttemptOption(option)
            {
                Position = AttemptOptions.Count + 1,
                MoveUpCommand = MoveStepUpCommand,
                MoveDownCommand = MoveStepDownCommand
            };
            attemptOption.PropertyChanged += OnAttemptOptionChanged;
            AttemptOptions.Add(attemptOption);
        }

        _previousAttemptOrders[exercise.Id] = currentOrder;
        if (correctIndex >= 0)
            _previousCorrectOptionIndexes[exercise.Id] = correctIndex;
        OnPropertyChanged(nameof(CanCheckAnswer));
    }

    private void UpdateStepNumbers()
    {
        for (var index = 0; index < AttemptOptions.Count; index++)
            AttemptOptions[index].Position = index + 1;
        OnPropertyChanged(nameof(CanCheckAnswer));
    }

    private void OnAttemptOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AttemptOption.IsSelected))
            OnPropertyChanged(nameof(CanCheckAnswer));
    }

    private void RefreshExercises()
    {
        var previousId = SelectedExercise?.Id;
        var mixedTutorialIds = _allExercises
            .Where(exercise => exercise.TutorialId.HasValue)
            .GroupBy(exercise => exercise.TutorialId!.Value)
            .Where(group => group.Select(exercise => exercise.Difficulty).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
            .Select(group => group.Key)
            .ToHashSet();
        var filteredExercises = _allExercises
            .Where(exercise => MatchesSelectedDifficulty(exercise, mixedTutorialIds))
            .ToList();

        Exercises.Clear();
        foreach (var exercise in filteredExercises)
            Exercises.Add(exercise);

        var previousModuleKey = SelectedModule?.Key;
        var modules = BuildTrainingModules(filteredExercises);
        modules = (SortModulesAscending
                ? modules.OrderBy(module => module.Title, StringComparer.OrdinalIgnoreCase)
                : modules.OrderByDescending(module => module.Title, StringComparer.OrdinalIgnoreCase))
            .ThenBy(module => module.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        TrainingModules.Clear();
        foreach (var module in modules)
            TrainingModules.Add(module);

        var target = _isRelatedLearningMode && _relatedTutorialId is int relatedId
            ? TrainingModules.FirstOrDefault(module => module.TutorialId == relatedId)
            : previousModuleKey is null ? null : TrainingModules.FirstOrDefault(module => module.Key == previousModuleKey);
        SelectedModule = target ?? TrainingModules.FirstOrDefault();
        if (previousId is not null && SelectedModule?.Exercises.FirstOrDefault(exercise => exercise.Id == previousId) is { } previousExercise)
            SelectedExercise = previousExercise;

        OnPropertyChanged(nameof(IsExercisesEmpty));
        OnPropertyChanged(nameof(ModuleCountText));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressPercent));
        RefreshPracticeExerciseChoices();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsPageViewModel.ShowHints))
            OnPropertyChanged(nameof(ShowHints));
    }

    private bool MatchesSelectedDifficulty(ExerciseDefinition exercise, HashSet<int> mixedTutorialIds) =>
        SelectedDifficulty switch
        {
            "All" => true,
            "Mixed" => exercise.TutorialId is int tutorialId && mixedTutorialIds.Contains(tutorialId),
            _ => string.Equals(exercise.Difficulty, SelectedDifficulty, StringComparison.OrdinalIgnoreCase)
        };

    private List<TrainingModule> BuildTrainingModules(IReadOnlyList<ExerciseDefinition> visibleExercises)
    {
        var modules = new List<TrainingModule>();
        var tutorials = TutorialCatalog.Tutorials.ToList();
        var matchedTutorialIds = tutorials.Select(tutorial => tutorial.Id).ToHashSet();

        foreach (var tutorial in tutorials)
        {
            var linkedExercises = visibleExercises
                .Where(exercise => exercise.TutorialId == tutorial.Id)
                .OrderBy(exercise => exercise.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var hasAnyLinkedExercise = _allExercises.Any(exercise => exercise.TutorialId == tutorial.Id);
            if (SelectedDifficulty == "Mixed" && linkedExercises.Count == 0)
                continue;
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
                _isRelatedLearningMode && _relatedTutorialMatches.TryGetValue(tutorial.Id, out var match) ? match.MatchType : null,
                _isRelatedLearningMode && _relatedTutorialMatches.TryGetValue(tutorial.Id, out match) ? match.MatchReason : null,
                linkedExercises,
                linkedExercises.Count > 0 && linkedExercises.All(exercise => _completedExerciseIds.Contains(exercise.Id)),
                tutorial.Id));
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
            OnPropertyChanged(nameof(HasTutorialManagementStatus));
            OnPropertyChanged(nameof(HasTutorialManagementError));
            OnPropertyChanged(nameof(HasModuleStatusContent));
            OnPropertyChanged(nameof(IsTutorialManagementBusy));
            OnPropertyChanged(nameof(HasTutorialMatchNotice));
        }
    }

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasErrorMessage));
        OnPropertyChanged(nameof(HasModuleStatusContent));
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
