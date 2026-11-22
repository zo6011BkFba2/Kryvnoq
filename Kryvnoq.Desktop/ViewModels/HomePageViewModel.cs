using Kryvnoq.Desktop.Models;
using Kryvnoq.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Kryvnoq.Desktop.ViewModels;

// Home owns queue state; navigation to tutorials is raised as an event so the triage page stays decoupled from Information.
public partial class HomePageViewModel : ViewModelBase
{
    private readonly ApiClient _apiClient;
    private readonly SettingsPageViewModel _settings;
    private readonly string _localDataDirectory;
    private List<Ticket> _allTickets = [];
    private string _priorityFilter = "All";
    private string _sortMode = "newest";
    private string _statusFilter = "Active";
    private const int PageSize = 50;
    private const int MaxImportHistoryEntries = 3;
    private CancellationTokenSource? _searchDebounce;
    private CancellationTokenSource? _dashboardRefreshCancellation;
    private CancellationTokenSource? _chatCancellationSource;
    private CancellationTokenSource? _relatedLearningPreviewCancellation;
    private int _independentBusyOperationCount;
    private string? _selectedScanPath;
    private bool _isRefreshingTickets;
    private bool _isPersistingSortMode;
    private Ticket? _lastSelectedTicket;
    private PendingTriageRefresh? _pendingTriageRefresh;

    // Keep only the active page in the bound collection; the API owns filtering and paging over large scans.
    public ObservableCollection<Ticket> Tickets { get; } = [];
    // Chat text is stored locally; only a bounded recent history is sent when the learner asks a new question.
    public ObservableCollection<ChatMessage> ChatMessages { get; } = [];
    // Limit local history to recent imports so it remains useful without growing indefinitely.
    public ObservableCollection<ScanImportHistoryEntry> ImportHistory { get; } = [];
    public InfomationPageViewModel? GlobalNotesViewModel { get; }
    // Keep the choices aligned with the API's accepted statuses; Resolved remains for older records.
    public List<string> Dispositions { get; } = ["Active", "Remediated", "False Positive", "Accepted Risk", "Resolved"];
    // MainViewModel handles this event because only it owns both page view models and tab navigation.
    public event Action<Ticket>? ViewRelatedTutorialsRequested;
    public event Action<int>? GeneratedTrainingModule;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _severeCount;

    [ObservableProperty]
    private int _highCount;

    [ObservableProperty]
    private int _mediumCount;

    [ObservableProperty]
    private int _lowCount;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _isChatEmpty = true;

    [ObservableProperty]
    private bool _hasSelectedTicket;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    private bool _isGridView;

    [ObservableProperty]
    private string _errorMessage = "";
    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private string _importPreviewMessage = "";

    [ObservableProperty]
    private bool _hasImportPreview;

    [ObservableProperty]
    private bool _isImportHistoryEmpty = true;

    [ObservableProperty]
    private Ticket? _selectedTicket;

    [ObservableProperty]
    private bool _isInspectorOpen;

    [ObservableProperty]
    private bool _isGlobalNotesOpen;

    [ObservableProperty]
    private string _selectedDisposition = "Active";

    [ObservableProperty]
    private string _triageNote = "";

    [ObservableProperty]
    private FindingHost? _selectedHostFinding;

    [ObservableProperty]
    private string _triageScope = "This host only";

    [ObservableProperty]
    private ApiClient.TutorialDto? _relatedLearningTutorial;

    [ObservableProperty]
    private bool _isRelatedLearningPreviewLoading;

    [ObservableProperty]
    private string _relatedLearningPreviewError = "";

    [ObservableProperty]
    private bool _isGeneratingRelatedModule;

    [ObservableProperty]
    private string _relatedModuleGenerationMessage = "";

    [ObservableProperty]
    private int _page = 1;

    [ObservableProperty]
    private int _pageCount = 1;

    [ObservableProperty]
    private int _filteredCount;

    // The view binds the inverse of IsGridView so there is one source of truth for the two layouts.
    public bool IsListView => !IsGridView;
    public double SidePanelWidth => IsInspectorOpen || IsGlobalNotesOpen || IsChatExpanded ? 380 : 0;
    // This also disables conflicting actions while dashboard refreshes or scan uploads are active.
    public bool CanInteract => !IsBusy;
    // Avoid submitting blank text or starting a second stream while one is already active.
    public bool CanSendChat => !IsChatBusy && !string.IsNullOrWhiteSpace(ChatInput);
    public bool NoSelectedTicket => !HasSelectedTicket;
    public Ticket? InspectedTicket => SelectedTicket ?? _lastSelectedTicket;
    public bool UseSelectedVulnerabilityContext
    {
        get => _settings.ChatUsesSelectedVulnerability;
        set
        {
            if (_settings.ChatUsesSelectedVulnerability == value)
                return;

            _settings.ChatUsesSelectedVulnerability = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
            OnPropertyChanged(nameof(TutorContextStatusText));
        }
    }
    public Task RefreshRelatedLearningPreviewAsync() => LoadRelatedLearningPreviewAsync(InspectedTicket);
    // This reflects both the user preference and a valid persisted finding ID, not merely row selection.
    public bool IsVulnerabilityContextAttached =>
        _settings.ChatUsesSelectedVulnerability &&
        InspectedTicket is { } ticket &&
        int.TryParse(ticket.Id, out _);
    public bool IsGeneralTutorMode => !_settings.ChatUsesSelectedVulnerability;
    public bool IsTutorContextUnavailable => _settings.ChatUsesSelectedVulnerability && !IsVulnerabilityContextAttached;
    public string TutorContextStatusText => IsVulnerabilityContextAttached
        ? "CONTEXT ATTACHED"
        : IsGeneralTutorMode ? "General mode — no finding attached" : "Select a finding to attach context";
    // Explicit empty-state text distinguishes a missing scanner description from an empty UI binding.
    public string SelectedDescription => string.IsNullOrWhiteSpace(InspectedTicket?.Description)
        ? "No description supplied."
        : InspectedTicket.Description;
    // Evidence explains what the scan observed; it is deliberately not reused as a suggested fix.
    public string SelectedEvidence => !string.IsNullOrWhiteSpace(SelectedHostFinding?.Evidence)
        ? SelectedHostFinding.Evidence
        : string.IsNullOrWhiteSpace(InspectedTicket?.Evidence) ? "No scan evidence supplied." : InspectedTicket.Evidence;
    // Never invent remediation when the vendor supplied no solution field.
    public string SelectedRemediation => string.IsNullOrWhiteSpace(InspectedTicket?.Remediation)
        ? "No vendor remediation supplied"
        : InspectedTicket.Remediation;
    public bool HasRelatedLearningPreview => RelatedLearningTutorial is not null;
    public string RelatedLearningExerciseTitle => RelatedLearningTutorial?.LinkedExercises.FirstOrDefault()?.Title
        ?? "No connected exercise yet";
    public bool IsRelatedLearningAiGenerateVisible => HasSelectedTicket && !IsGeneratingRelatedModule;
    public bool HasMultipleAffectedHosts => (InspectedTicket?.AffectedHostCount ?? 0) > 1;
    public string SelectedHostName => SelectedHostFinding?.Host ?? InspectedTicket?.Host ?? "Unknown host";
    public List<string> TriageScopes => ["This host only", $"All {InspectedTicket?.AffectedHostCount ?? 0} affected hosts"];
    public bool HasRelatedModuleGenerationMessage => !string.IsNullOrWhiteSpace(RelatedModuleGenerationMessage);
    public string IdSortLabel => GetSortLabel("ID", "id");
    public string VulnerabilitySortLabel => GetSortLabel("Vulnerability", "title");
    public string SeveritySortLabel => GetSortLabel("Severity", "severity");
    public string CveSortLabel => GetSortLabel("CVE", "cve");
    public string PluginSortLabel => GetSortLabel("Plugin ID", "plugin");
    public string StatusSortLabel => GetSortLabel("Status", "status");
    public string HostSortLabel => GetSortLabel("Affected hosts", "hosts");

    partial void OnIsInspectorOpenChanged(bool value) => OnPropertyChanged(nameof(SidePanelWidth));
    partial void OnIsGlobalNotesOpenChanged(bool value) => OnPropertyChanged(nameof(SidePanelWidth));
    partial void OnIsChatExpandedChanged(bool value) => OnPropertyChanged(nameof(SidePanelWidth));

    [ObservableProperty]
    private string _chatInput = "";

    [ObservableProperty]
    private bool _isChatBusy;

    [ObservableProperty]
    private bool _isChatExpanded = true;

    [ObservableProperty]
    private bool _isChatVisible = true;

    [ObservableProperty]
    private string _chatErrorMessage = "";

    // Status and error are separate so a failed local model request is not presented as progress.
    public string ChatStatusMessage { get; private set; } = "";

    // Share settings and the API client with other tabs so defaults and connection behavior stay consistent.
    public HomePageViewModel(
        ApiClient apiClient,
        SettingsPageViewModel settings,
        InfomationPageViewModel? information = null,
        string? localDataDirectory = null)
    {
        _apiClient = apiClient;
        _settings = settings;
        _localDataDirectory = localDataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kryvnoq");
        GlobalNotesViewModel = information;
        _priorityFilter = settings.DefaultPriorityFilter;
        _statusFilter = settings.DefaultStatusFilter;
        _sortMode = GetSortToken(settings.DefaultSort);
        IsChatVisible = settings.ChatAssistantEnabled;
        IsChatExpanded = IsChatVisible;
        settings.PropertyChanged += OnSettingsChanged;
        settings.DataCleared += OnDataCleared;
        LoadChatHistory();
        LoadImportHistory();
        _ = RefreshAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = SearchDebouncedAsync();
    partial void OnSelectedTicketChanged(Ticket? value)
    {
        if (value is not null && _pendingTriageRefresh is { } pending && value.Id != pending.FindingId)
            _pendingTriageRefresh = null;

        if (value is not null)
            _lastSelectedTicket = value;
        else if (!_isRefreshingTickets)
            _lastSelectedTicket = null;

        OnPropertyChanged(nameof(InspectedTicket));
        OnPropertyChanged(nameof(SelectedDescription));
        OnPropertyChanged(nameof(SelectedEvidence));
        OnPropertyChanged(nameof(SelectedRemediation));
        OnPropertyChanged(nameof(HasMultipleAffectedHosts));
        OnPropertyChanged(nameof(SelectedHostName));
        OnPropertyChanged(nameof(TriageScopes));
        OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
        OnPropertyChanged(nameof(IsTutorContextUnavailable));
        OnPropertyChanged(nameof(TutorContextStatusText));

        if (value is null && _isRefreshingTickets)
            return;

        if (value is null)
        {
            SelectedHostFinding = null;
            HasSelectedTicket = false;
            IsInspectorOpen = false;
            SelectedDisposition = "Active";
            TriageNote = "";
            _ = LoadRelatedLearningPreviewAsync(null);
            return;
        }

        HasSelectedTicket = true;
        TriageScope = "This host only";
        SelectedHostFinding = value.Hosts.FirstOrDefault();
        SelectedDisposition = (SelectedHostFinding?.Status ?? value.Status) switch
        {
            null or "Open" => "Active",
            "Active" => "Active",
            "Remediated" => "Remediated",
            "False Positive" => "False Positive",
            "Accepted Risk" => "Accepted Risk",
            "Resolved" => "Resolved",
            _ => "Active"
        };
        TriageNote = SelectedHostFinding?.TriageNote ?? value.TriageNote ?? "";

        if (!_isRefreshingTickets)
        {
            var isAnyPanelOpen = IsInspectorOpen || IsGlobalNotesOpen || IsChatExpanded;
            if (isAnyPanelOpen)
            {
                if (!IsInspectorOpen && _settings.SwitchToInspectorTabOnSelect)
                {
                    IsInspectorOpen = true;
                    IsChatExpanded = false;
                    IsGlobalNotesOpen = false;
                }
            }
            else if (_settings.AutoOpenInspectorOnSelect)
            {
                IsInspectorOpen = true;
            }
        }

        _ = LoadRelatedLearningPreviewAsync(value);
    }
    partial void OnSelectedHostFindingChanged(FindingHost? value)
    {
        OnPropertyChanged(nameof(SelectedEvidence));
        OnPropertyChanged(nameof(SelectedHostName));
        if (value is null)
            return;
        SelectedDisposition = value.Status switch
        {
            "Open" => "Active",
            "Remediated" => "Remediated",
            "False Positive" => "False Positive",
            "Accepted Risk" => "Accepted Risk",
            "Resolved" => "Resolved",
            _ => "Active"
        };
        TriageNote = value.TriageNote ?? "";
    }
    partial void OnRelatedLearningTutorialChanged(ApiClient.TutorialDto? value)
    {
        OnPropertyChanged(nameof(HasRelatedLearningPreview));
        OnPropertyChanged(nameof(RelatedLearningExerciseTitle));
        OnPropertyChanged(nameof(IsRelatedLearningAiGenerateVisible));
    }
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanInteract));
    partial void OnIsChatBusyChanged(bool value) => OnPropertyChanged(nameof(CanSendChat));
    partial void OnChatInputChanged(string value) => OnPropertyChanged(nameof(CanSendChat));
    partial void OnHasSelectedTicketChanged(bool value)
    {
        OnPropertyChanged(nameof(NoSelectedTicket));
        OnPropertyChanged(nameof(IsRelatedLearningAiGenerateVisible));
    }
    partial void OnIsRelatedLearningPreviewLoadingChanged(bool value) => OnPropertyChanged(nameof(IsRelatedLearningAiGenerateVisible));
    partial void OnIsGeneratingRelatedModuleChanged(bool value) => OnPropertyChanged(nameof(IsRelatedLearningAiGenerateVisible));
    partial void OnRelatedModuleGenerationMessageChanged(string value) => OnPropertyChanged(nameof(HasRelatedModuleGenerationMessage));

    private void OnDataCleared(object? sender, EventArgs e)
    {
        _lastSelectedTicket = null;
        SelectedTicket = null;
        HasSelectedTicket = false;
        IsInspectorOpen = false;
        TriageNote = "";
        OnPropertyChanged(nameof(InspectedTicket));
        OnPropertyChanged(nameof(SelectedDescription));
        OnPropertyChanged(nameof(SelectedEvidence));
        OnPropertyChanged(nameof(SelectedRemediation));
        OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
        OnPropertyChanged(nameof(IsTutorContextUnavailable));
        OnPropertyChanged(nameof(TutorContextStatusText));
        Page = 1;
        _ = RefreshAsync();
    }

    // Latest-request-wins: publish the replacement before cancellation, then ignore completions that no longer own the slot.
    [RelayCommand]
    private async Task RefreshAsync()
    {
        var request = new CancellationTokenSource();
        // Exchange establishes the newest request as the sole writer before the previous HTTP query is cancelled.
        var previousRequest = Interlocked.Exchange(ref _dashboardRefreshCancellation, request);
        previousRequest?.Cancel();

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Loading dashboard...";
        try
        {
            await LoadDashboardAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (ReferenceEquals(Volatile.Read(ref _dashboardRefreshCancellation), request))
                StatusMessage = $"Loaded {TotalCount} vulnerabilities.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ReferenceEquals(Volatile.Read(ref _dashboardRefreshCancellation), request))
        {
            ErrorMessage = $"Could not load dashboard data: {ex.Message}";
            StatusMessage = "";
        }
        finally
        {
            // A superseded request must not clear busy state owned by the newer request.
            if (ReferenceEquals(Interlocked.CompareExchange(ref _dashboardRefreshCancellation, null, request), request))
                IsBusy = _independentBusyOperationCount > 0;
            request.Dispose();
        }
    }

    private void BeginIndependentBusyOperation()
    {
        // Upload preview/import work can overlap a refresh; count it separately so refresh completion cannot clear Busy early.
        _independentBusyOperationCount++;
        IsBusy = true;
    }

    private void EndIndependentBusyOperation()
    {
        _independentBusyOperationCount--;
        IsBusy = _independentBusyOperationCount > 0 || Volatile.Read(ref _dashboardRefreshCancellation) is not null;
    }

    private void LoadImportHistory()
    {
        try
        {
            var path = GetImportHistoryPath();
            if (!File.Exists(path))
                return;

            var history = JsonSerializer.Deserialize<List<ScanImportHistoryEntry>>(File.ReadAllText(path)) ?? [];
            foreach (var entry in history.Take(MaxImportHistoryEntries))
                ImportHistory.Add(entry);
            IsImportHistoryEmpty = ImportHistory.Count == 0;
            if (history.Count > MaxImportHistoryEntries)
                SaveImportHistory();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not load import history: {ex.Message}";
        }
    }

    private void SaveImportHistory()
    {
        try
        {
            var path = GetImportHistoryPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(ImportHistory.Take(MaxImportHistoryEntries).ToList()));
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not save import history: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task PreviewScanAsync(string filePath)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(filePath))
            return;

        _selectedScanPath = filePath;
        HasImportPreview = false;
        BeginIndependentBusyOperation();
        ErrorMessage = "";
        StatusMessage = "Analyzing scan...";
        try
        {
            var preview = await _apiClient.PreviewScanAsync(filePath);
            ImportPreviewMessage = $"{preview.ParsedRows} valid rows; {preview.ImportedRows} new; " +
                                   $"{preview.DuplicateRows} duplicates; {preview.SkippedRows} skipped.";
            HasImportPreview = true;
            StatusMessage = "Review the import summary, then confirm to save.";
        }
        catch (Exception ex)
        {
            _selectedScanPath = null;
            ErrorMessage = $"Could not preview scan: {ex.Message}";
            StatusMessage = "";
        }
        finally
        {
            EndIndependentBusyOperation();
        }
    }

    [RelayCommand]
    private async Task ConfirmImportAsync()
    {
        if (IsBusy || !HasImportPreview || string.IsNullOrWhiteSpace(_selectedScanPath))
            return;

        BeginIndependentBusyOperation();
        ErrorMessage = "";
        StatusMessage = "Importing scan...";
        try
        {
            var result = await _apiClient.UploadScanAsync(_selectedScanPath);
            var entry = new ScanImportHistoryEntry(
                Path.GetFileName(_selectedScanPath),
                DateTimeOffset.Now,
                result.ImportedRows,
                result.DuplicateRows,
                result.SkippedRows);
            ImportHistory.Insert(0, entry);
            while (ImportHistory.Count > MaxImportHistoryEntries)
                ImportHistory.RemoveAt(ImportHistory.Count - 1);
            IsImportHistoryEmpty = ImportHistory.Count == 0;
            SaveImportHistory();

            _selectedScanPath = null;
            HasImportPreview = false;
            ImportPreviewMessage = "";
            Page = 1;
            await RefreshAsync();
            StatusMessage = $"Imported {result.ImportedRows} vulnerabilities; " +
                            $"{result.DuplicateRows} duplicates skipped.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not import scan: {ex.Message}";
            StatusMessage = "";
        }
        finally
        {
            EndIndependentBusyOperation();
        }
    }

    [RelayCommand]
    private async Task SetPriorityAsync(string priority)
    {
        _priorityFilter = priority;
        Page = 1;
        await RefreshAsync();
    }

    [RelayCommand]
    private void SetViewMode(string mode)
    {
        IsGridView = string.Equals(mode, "Grid", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void ToggleChat()
    {
        IsChatExpanded = IsChatVisible && !IsChatExpanded;
        if (IsChatExpanded)
        {
            IsInspectorOpen = false;
            IsGlobalNotesOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleInspector()
    {
        IsInspectorOpen = !IsInspectorOpen;
        if (IsInspectorOpen)
        {
            IsChatExpanded = false;
            IsGlobalNotesOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleGlobalNotes()
    {
        IsGlobalNotesOpen = !IsGlobalNotesOpen;
        if (IsGlobalNotesOpen)
        {
            IsInspectorOpen = false;
            IsChatExpanded = false;
        }
    }

    // Do not load tutorial content in Home; the owning page receives the selected finding and applies its own filters.
    [RelayCommand]
    private void ViewRelatedTutorials()
    {
        if (InspectedTicket is not { } ticket)
            return;

        IsInspectorOpen = false;
        ViewRelatedTutorialsRequested?.Invoke(ticket);
    }

    [RelayCommand]
    private async Task GenerateRelatedModuleWithAiAsync()
    {
        if (InspectedTicket is not { } ticket || !int.TryParse(ticket.Id, out var vulnerabilityId) || IsGeneratingRelatedModule)
            return;

        IsGeneratingRelatedModule = true;
        RelatedModuleGenerationMessage = "Generating a finding-specific learning module locally...";
        try
        {
            var topic = string.Join(" — ", new[] { ticket.Title, ticket.Cve, ticket.PluginId }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            var difficulty = ticket.Priority?.ToLowerInvariant() switch
            {
                "critical" or "severe" => "Advanced",
                "high" => "Intermediate",
                _ => "Beginner"
            };
            var tutorialId = await _apiClient.GenerateTrainingModuleAsync(topic, difficulty, vulnerabilityId);
            RelatedModuleGenerationMessage = "Module generated and saved.";
            GeneratedTrainingModule?.Invoke(tutorialId);
        }
        catch (Exception ex)
        {
            RelatedModuleGenerationMessage = $"Could not generate module: {ex.Message}";
        }
        finally
        {
            IsGeneratingRelatedModule = false;
        }
    }

    private async Task LoadRelatedLearningPreviewAsync(Ticket? ticket)
    {
        var request = new CancellationTokenSource();
        var previousRequest = Interlocked.Exchange(ref _relatedLearningPreviewCancellation, request);
        previousRequest?.Cancel();
        RelatedLearningTutorial = null;
        RelatedLearningPreviewError = "";
        if (ticket is null)
        {
            IsRelatedLearningPreviewLoading = false;
            request.Dispose();
            return;
        }

        IsRelatedLearningPreviewLoading = true;
        try
        {
            var category = InfomationPageViewModel.InferOwaspCategory(ticket.Title, ticket.Description, ticket.PluginName);
            var result = await _apiClient.GetTutorialsAsync(
                tag: category,
                cve: ticket.Cve ?? "",
                cancellationToken: request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Volatile.Read(ref _relatedLearningPreviewCancellation), request))
                return;

            RelatedLearningTutorial = result.Tutorials.FirstOrDefault();
            if (RelatedLearningTutorial is null)
                RelatedLearningPreviewError = result.MatchNotice ?? "No related learning material is available.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ReferenceEquals(Volatile.Read(ref _relatedLearningPreviewCancellation), request))
        {
            RelatedLearningPreviewError = $"Could not load related learning: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _relatedLearningPreviewCancellation, null, request), request))
                IsRelatedLearningPreviewLoading = false;
            request.Dispose();
        }
    }

    // Slice history before serialization so long-running sessions cannot create unbounded requests to the local model.
    [RelayCommand]
    private async Task SendChatAsync()
    {
        var prompt = ChatInput.Trim();
        if (IsChatBusy || prompt.Length == 0)
            return;

        var history = ChatMessages.Select(message => new ApiClient.ChatTurn
        {
            Role = message.Role,
            Content = message.Content
        }).TakeLast(20).ToList();
        ChatMessages.Add(new ChatMessage("user", prompt));
        IsChatEmpty = false;
        ChatMessages.Add(new ChatMessage("assistant", ""));
        ChatInput = "";
        ChatErrorMessage = "";
        SetChatStatusMessage("");
        IsChatBusy = true;
        using var cancellationSource = new CancellationTokenSource();
        _chatCancellationSource = cancellationSource;

        try
        {
            int? vulnerabilityId = _settings.ChatUsesSelectedVulnerability &&
                                   int.TryParse(InspectedTicket?.Id, out var id) ? id : null;
            var response = new StringBuilder();
            await foreach (var token in _apiClient.StreamChatAsync(history, prompt, vulnerabilityId, cancellationSource.Token))
            {
                response.Append(token);
                ChatMessages[^1] = new ChatMessage("assistant", response.ToString());
            }

            if (response.Length == 0)
                throw new InvalidOperationException("The local tutor returned an empty response.");

            SaveChatHistory();
        }
        catch (OperationCanceledException) when (cancellationSource.IsCancellationRequested)
        {
            // Cancelled by user (StopChat) or programmatically. Treat partial assistant content as handled.
            if (ChatMessages.Count > 0 && ChatMessages[^1].Role == "assistant" && ChatMessages[^1].Content.Length == 0)
                ChatMessages.RemoveAt(ChatMessages.Count - 1);
            SaveChatHistory();
        }
        catch (Exception ex)
        {
            ChatErrorMessage = ex.Message;
            if (ChatMessages.Count > 0 && ChatMessages[^1].Role == "assistant" && ChatMessages[^1].Content.Length == 0)
                ChatMessages.RemoveAt(ChatMessages.Count - 1);
            SaveChatHistory();
        }
        finally
        {
            _chatCancellationSource = null;
            IsChatBusy = false;
        }
    }

    // Cancellation stops generation but preserves any useful partial answer already streamed to the learner.
    [RelayCommand]
    private void StopChat() => _chatCancellationSource?.Cancel();

    [RelayCommand]
    private void ResetTutorDefaults()
    {
        _settings.ChatAssistantEnabled = true;
        _settings.ChatUsesSelectedVulnerability = true;
        SetChatStatusMessage("Tutor settings restored to defaults. The Ollama model is managed by API configuration.");
    }

    [RelayCommand]
    private void ClearChat()
    {
        ChatMessages.Clear();
        IsChatEmpty = true;
        ChatErrorMessage = "";
        SetChatStatusMessage("");
        SaveChatHistory();
    }

    private void SetChatStatusMessage(string message)
    {
        ChatStatusMessage = message;
        OnPropertyChanged(nameof(ChatStatusMessage));
    }

    [RelayCommand]
    private async Task SetSortAsync(string mode)
    {
        _sortMode = mode switch
        {
            "IdAsc" => "id-asc",
            "IdDesc" => "id-desc",
            "TitleAsc" => "title-asc",
            "TitleDesc" => "title-desc",
            "SeverityAsc" => "severity-asc",
            "SeverityDesc" => "severity-desc",
            "CveAsc" => "cve-asc",
            "CveDesc" => "cve-desc",
            "PluginAsc" => "plugin-asc",
            "PluginDesc" => "plugin-desc",
            "StatusAsc" => "status-asc",
            "StatusDesc" => "status-desc",
            "HostAsc" => "hosts-asc",
            "HostDesc" => "hosts-desc",
            "HostsAsc" => "hosts-asc",
            "HostsDesc" => "hosts-desc",
            _ => "newest"
        };
        PersistSelectedSort();
        await ApplySortAsync();
    }

    [RelayCommand]
    private Task SortByColumnAsync(string column)
    {
        var key = column.ToLowerInvariant() switch
        {
            "id" => "id",
            "name" => "title",
            "severity" => "severity",
            "cve" => "cve",
            "plugin" => "plugin",
            "status" => "status",
            "host" or "hosts" => "hosts",
            _ => null
        };
        if (key is null)
            return Task.CompletedTask;

        var ascending = !_sortMode.Equals($"{key}-asc", StringComparison.OrdinalIgnoreCase);
        _sortMode = $"{key}-{(ascending ? "asc" : "desc")}";
        PersistSelectedSort();
        return ApplySortAsync();
    }

    private async Task ApplySortAsync()
    {
        OnPropertyChanged(nameof(IdSortLabel));
        OnPropertyChanged(nameof(VulnerabilitySortLabel));
        OnPropertyChanged(nameof(SeveritySortLabel));
        OnPropertyChanged(nameof(CveSortLabel));
        OnPropertyChanged(nameof(PluginSortLabel));
        OnPropertyChanged(nameof(StatusSortLabel));
        OnPropertyChanged(nameof(HostSortLabel));
        Page = 1;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SetStatusFilterAsync(string status)
    {
        _statusFilter = status;
        Page = 1;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        _searchDebounce?.Cancel();
        _priorityFilter = _settings.DefaultPriorityFilter;
        _sortMode = GetSortToken(_settings.DefaultSort);
        OnPropertyChanged(nameof(IdSortLabel));
        OnPropertyChanged(nameof(VulnerabilitySortLabel));
        OnPropertyChanged(nameof(SeveritySortLabel));
        OnPropertyChanged(nameof(CveSortLabel));
        OnPropertyChanged(nameof(PluginSortLabel));
        OnPropertyChanged(nameof(StatusSortLabel));
        OnPropertyChanged(nameof(HostSortLabel));
        _statusFilter = _settings.DefaultStatusFilter;
        SearchText = "";
        Page = 1;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SaveTriageAsync()
    {
        if (InspectedTicket is null || !int.TryParse(InspectedTicket.Id, out var id))
            return;

        var findingId = InspectedTicket.Id;
        var inspectorWasOpen = IsInspectorOpen;
        var disposition = SelectedDisposition;
        var triageNote = TriageNote;
        BeginIndependentBusyOperation();
        ErrorMessage = "";
        try
        {
            var updateAllHosts = TriageScope.StartsWith("All ", StringComparison.Ordinal) &&
                                 InspectedTicket.Hosts.Count > 1;
            var ids = updateAllHosts
                ? InspectedTicket.Hosts.Select(host => host.Id).Distinct().ToList()
                : SelectedHostFinding is { } selectedHost ? [selectedHost.Id] : [id];
            if (updateAllHosts)
                await _apiClient.UpdateVulnerabilityStatusesAsync(ids, disposition, triageNote);
            else
                await _apiClient.UpdateVulnerabilityStatusAsync(ids[0], disposition, triageNote);
            if (InspectedTicket is { } inspectedTicket)
            {
                var selectedHostId = SelectedHostFinding?.Id;
                var updatedHosts = inspectedTicket.Hosts.Select(host => ids.Contains(host.Id)
                    ? host with { Status = disposition, TriageNote = triageNote }
                    : host).ToList();
                var updatedTicket = inspectedTicket with
                {
                    Status = ids.Count == inspectedTicket.AffectedHostCount ? disposition : inspectedTicket.Status,
                    TriageNote = triageNote,
                    Hosts = updatedHosts
                };
                _lastSelectedTicket = updatedTicket;
                if (SelectedTicket?.Id == inspectedTicket.Id)
                    SelectedTicket = updatedTicket;
                SelectedHostFinding = updatedHosts.FirstOrDefault(host => host.Id == selectedHostId);
                OnPropertyChanged(nameof(InspectedTicket));
                _pendingTriageRefresh = new PendingTriageRefresh(
                    findingId,
                    inspectorWasOpen,
                    selectedHostId,
                    ids.ToHashSet(),
                    disposition,
                    triageNote,
                    updatedTicket);
            }
            var keepFindingVisible = string.Equals(_statusFilter, "Active", StringComparison.OrdinalIgnoreCase) &&
                                     !string.Equals(disposition, "Active", StringComparison.OrdinalIgnoreCase);
            if (keepFindingVisible)
                _statusFilter = "All";
            await RefreshAsync();
            StatusMessage = keepFindingVisible
                ? $"Saved as {disposition}. Status filter changed to All to keep this finding visible."
                : ids.Count > 1 ? $"Updated {ids.Count} affected hosts." : "Triage disposition and note saved.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not update vulnerability status: {ex.Message}";
        }
        finally
        {
            EndIndependentBusyOperation();
        }
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (Page >= PageCount || IsBusy)
            return;

        Page++;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (Page <= 1 || IsBusy)
            return;

        Page--;
        await RefreshAsync();
    }

    private async Task SearchDebouncedAsync()
    {
        _searchDebounce?.Cancel();
        _searchDebounce?.Dispose();
        var debounce = _searchDebounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(300, debounce.Token);
            Page = 1;
            await RefreshAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task LoadDashboardAsync(CancellationToken cancellationToken)
    {
        var summary = await _apiClient.GetDashboardSummaryAsync(
            Page,
            PageSize,
            SearchText,
            _priorityFilter,
            _statusFilter,
            _sortMode,
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        TotalCount = summary.Counts.Total;
        SevereCount = summary.Counts.Severe;
        HighCount = summary.Counts.High;
        MediumCount = summary.Counts.Medium;
        LowCount = summary.Counts.Low;
        FilteredCount = summary.FilteredCount;
        PageCount = Math.Max(1, (FilteredCount + PageSize - 1) / PageSize);

        _allTickets = summary.Vulnerabilities.Select(v =>
        {
            var hosts = v.Hosts.Select(host => new FindingHost(
                host.Id, host.Host, host.Severity, host.Status, host.Evidence, host.TriageNote)).ToList();
            var host = hosts.FirstOrDefault()?.Host ?? v.Host ?? "Unknown host";
            return new Ticket(
                (v.RepresentativeId > 0 ? v.RepresentativeId : v.Id).ToString(),
                v.PluginName ?? v.Cve ?? (string.IsNullOrWhiteSpace(v.PluginId) ? "Unidentified finding" : $"Plugin {v.PluginId}"),
                v.PluginId,
                v.PluginName,
                v.Cve,
                v.HighestSeverity ?? v.Severity ?? "Unknown",
                v.AggregateStatus ?? v.Status ?? "Active",
                host,
                v.Description,
                v.Evidence,
                v.Remediation,
                v.TriageNote,
                GetTicketRowPadding())
            {
                AffectedHostCount = Math.Max(1, v.AffectedHostCount == 0 ? hosts.Count : v.AffectedHostCount),
                ActiveHostCount = v.ActiveHostCount,
                RemediatedHostCount = v.RemediatedHostCount,
                Hosts = hosts
            };
        }).ToList();

        var selectedTicketId = SelectedTicket?.Id ?? _lastSelectedTicket?.Id;
        if (_pendingTriageRefresh is { } pendingTriage)
            selectedTicketId = pendingTriage.FindingId;
        _isRefreshingTickets = true;
        try
        {
            Tickets.Clear();
            foreach (var ticket in _allTickets)
                Tickets.Add(ticket);

            if (selectedTicketId is not null)
                SelectedTicket = Tickets.FirstOrDefault(ticket => ticket.Id == selectedTicketId);
        }
        finally
        {
            _isRefreshingTickets = false;
        }
        IsEmpty = Tickets.Count == 0;

        if (_pendingTriageRefresh is { } pending && pending.FindingId == selectedTicketId)
        {
            var selectedIndex = -1;
            for (var index = 0; index < Tickets.Count; index++)
            {
                if (Tickets[index].Id == pending.FindingId)
                {
                    selectedIndex = index;
                    break;
                }
            }

            if (selectedIndex >= 0)
            {
                var refreshed = Tickets[selectedIndex];
                var updatedHosts = refreshed.Hosts.Select(host => pending.HostIds.Contains(host.Id)
                    ? host with { Status = pending.Disposition, TriageNote = pending.TriageNote }
                    : host).ToList();
                var allHostsUpdated = updatedHosts.Count == 0 || pending.HostIds.Count >= refreshed.AffectedHostCount;
                var status = allHostsUpdated ? pending.Disposition : GetAggregateStatusAfterTriage(refreshed, updatedHosts);
                var updated = refreshed with { Status = status, TriageNote = pending.TriageNote, Hosts = updatedHosts };
                Tickets[selectedIndex] = updated;
                var allTicketsIndex = _allTickets.FindIndex(ticket => ticket.Id == pending.FindingId);
                if (allTicketsIndex >= 0)
                    _allTickets[allTicketsIndex] = updated;

                SelectedTicket = updated;
                _lastSelectedTicket = updated;
                SelectedHostFinding = updatedHosts.FirstOrDefault(host => host.Id == pending.SelectedHostId)
                    ?? updatedHosts.FirstOrDefault();
                SelectedDisposition = pending.Disposition;
                TriageNote = pending.TriageNote;
                HasSelectedTicket = true;
                IsInspectorOpen = pending.InspectorWasOpen;
                OnPropertyChanged(nameof(InspectedTicket));
                OnPropertyChanged(nameof(SelectedDescription));
                OnPropertyChanged(nameof(SelectedEvidence));
                OnPropertyChanged(nameof(SelectedRemediation));
            }
            else
            {
                _lastSelectedTicket = pending.UpdatedTicket;
                HasSelectedTicket = true;
                IsInspectorOpen = pending.InspectorWasOpen;
                SelectedDisposition = pending.Disposition;
                TriageNote = pending.TriageNote;
                OnPropertyChanged(nameof(InspectedTicket));
                OnPropertyChanged(nameof(SelectedDescription));
                OnPropertyChanged(nameof(SelectedEvidence));
                OnPropertyChanged(nameof(SelectedRemediation));
            }
        }

        if (selectedTicketId is not null && SelectedTicket is null && _lastSelectedTicket is not null)
        {
            HasSelectedTicket = _lastSelectedTicket is not null;
            IsInspectorOpen = _pendingTriageRefresh?.InspectorWasOpen ?? (_lastSelectedTicket is not null);
            OnPropertyChanged(nameof(InspectedTicket));
            OnPropertyChanged(nameof(SelectedDescription));
            OnPropertyChanged(nameof(SelectedEvidence));
            OnPropertyChanged(nameof(SelectedRemediation));
            OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
            OnPropertyChanged(nameof(IsTutorContextUnavailable));
            OnPropertyChanged(nameof(TutorContextStatusText));
        }
        else if (selectedTicketId is not null && SelectedTicket is null)
        {
            _lastSelectedTicket = null;
            HasSelectedTicket = false;
            IsInspectorOpen = false;
            IsGlobalNotesOpen = false;
            TriageNote = "";
            OnPropertyChanged(nameof(InspectedTicket));
            OnPropertyChanged(nameof(SelectedDescription));
            OnPropertyChanged(nameof(SelectedEvidence));
            OnPropertyChanged(nameof(SelectedRemediation));
            OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
            OnPropertyChanged(nameof(IsTutorContextUnavailable));
            OnPropertyChanged(nameof(TutorContextStatusText));
        }

        if (_pendingTriageRefresh?.FindingId == selectedTicketId)
            _pendingTriageRefresh = null;

    }

    private void LoadChatHistory()
    {
        try
        {
            var path = GetChatHistoryPath();
            if (!File.Exists(path))
                return;

            var history = JsonSerializer.Deserialize<List<ChatMessage>>(File.ReadAllText(path)) ?? [];
            foreach (var message in history.TakeLast(100))
                ChatMessages.Add(message);
            IsChatEmpty = ChatMessages.Count == 0;
        }
        catch (Exception ex)
        {
            ChatErrorMessage = $"Could not load local chat history: {ex.Message}";
        }
    }

    private void SaveChatHistory()
    {
        try
        {
            var path = GetChatHistoryPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(ChatMessages.ToList()));
        }
        catch (Exception ex)
        {
            ChatErrorMessage = $"Could not save local chat history: {ex.Message}";
        }
    }

    private string GetChatHistoryPath() => Path.Combine(_localDataDirectory, "chat-history.json");

    private string GetImportHistoryPath() => Path.Combine(_localDataDirectory, "import-history.json");

    // Centralize row sizing so list and card presentations use the same density preference.
    public Thickness GetTicketRowPadding() => _settings.SelectedDensity == "Compact"
        ? new Thickness(8, 4)
        : new Thickness(10, 11);

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsPageViewModel.SelectedDensity):
                for (var index = 0; index < Tickets.Count; index++)
                    Tickets[index] = Tickets[index] with { RowPadding = GetTicketRowPadding() };
                break;
            case nameof(SettingsPageViewModel.DefaultSort):
                if (_isPersistingSortMode)
                    break;
                _sortMode = GetSortToken(_settings.DefaultSort);
                OnPropertyChanged(nameof(IdSortLabel));
                OnPropertyChanged(nameof(VulnerabilitySortLabel));
                OnPropertyChanged(nameof(SeveritySortLabel));
                OnPropertyChanged(nameof(CveSortLabel));
                OnPropertyChanged(nameof(PluginSortLabel));
                OnPropertyChanged(nameof(StatusSortLabel));
                OnPropertyChanged(nameof(HostSortLabel));
                Page = 1;
                _ = RefreshAsync();
                break;
            case nameof(SettingsPageViewModel.DefaultPriorityFilter):
                _priorityFilter = _settings.DefaultPriorityFilter;
                Page = 1;
                _ = RefreshAsync();
                break;
            case nameof(SettingsPageViewModel.DefaultStatusFilter):
                _statusFilter = _settings.DefaultStatusFilter;
                Page = 1;
                _ = RefreshAsync();
                break;
            case nameof(SettingsPageViewModel.ChatAssistantEnabled):
                IsChatVisible = _settings.ChatAssistantEnabled;
                if (!IsChatVisible)
                {
                    IsChatExpanded = false;
                    IsInspectorOpen = !IsGlobalNotesOpen && HasSelectedTicket;
                }
                break;
            case nameof(SettingsPageViewModel.ChatUsesSelectedVulnerability):
                OnPropertyChanged(nameof(UseSelectedVulnerabilityContext));
                OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
                OnPropertyChanged(nameof(IsGeneralTutorMode));
                OnPropertyChanged(nameof(IsTutorContextUnavailable));
                OnPropertyChanged(nameof(TutorContextStatusText));
                break;
        }
    }

    private static string GetSortToken(string? sort) => sort switch
    {
        "ID low to high" => "id-asc",
        "ID high to low" => "id-desc",
        "Title A to Z" => "title-asc",
        "Title Z to A" => "title-desc",
        "Severity low to high" => "severity-asc",
        "Severity high to low" => "severity-desc",
        "CVE A to Z" => "cve-asc",
        "CVE Z to A" => "cve-desc",
        "Plugin ID low to high" => "plugin-asc",
        "Plugin ID high to low" => "plugin-desc",
        "Status A to Z" => "status-asc",
        "Status Z to A" => "status-desc",
        "Host A to Z" => "host-asc",
        "Host Z to A" => "host-desc",
        "Affected hosts low to high" => "hosts-asc",
        "Affected hosts high to low" => "hosts-desc",
        _ => "severity-desc"
    };

    private void PersistSelectedSort()
    {
        var selectedSort = _sortMode switch
        {
            "id-asc" => "ID low to high",
            "id-desc" => "ID high to low",
            "title-asc" => "Title A to Z",
            "title-desc" => "Title Z to A",
            "severity-asc" => "Severity low to high",
            "severity-desc" => "Severity high to low",
            "cve-asc" => "CVE A to Z",
            "cve-desc" => "CVE Z to A",
            "plugin-asc" => "Plugin ID low to high",
            "plugin-desc" => "Plugin ID high to low",
            "status-asc" => "Status A to Z",
            "status-desc" => "Status Z to A",
            "host-asc" => "Host A to Z",
            "host-desc" => "Host Z to A",
            "hosts-asc" => "Affected hosts low to high",
            "hosts-desc" => "Affected hosts high to low",
            _ => "Severity high to low"
        };

        _isPersistingSortMode = true;
        try
        {
            _settings.DefaultSort = selectedSort;
        }
        finally
        {
            _isPersistingSortMode = false;
        }
    }

    private string GetSortLabel(string label, string key)
    {
        if (!_sortMode.StartsWith($"{key}-", StringComparison.OrdinalIgnoreCase))
            return label;

        var direction = _sortMode.EndsWith("-asc", StringComparison.OrdinalIgnoreCase) ? "▼" : "▲";
        return $"{label} {direction}";
    }

    private static string GetAggregateStatusAfterTriage(Ticket refreshed, IReadOnlyList<FindingHost> hosts)
    {
        var remediatedCount = hosts.Count(host => host.Status is "Remediated" or "Resolved");
        if (remediatedCount == hosts.Count && hosts.Count > 0)
            return "Remediated";
        if (remediatedCount > 0)
            return $"Partially Remediated ({remediatedCount}/{hosts.Count})";
        return refreshed.Status;
    }

    private sealed record PendingTriageRefresh(
        string FindingId,
        bool InspectorWasOpen,
        int? SelectedHostId,
        HashSet<int> HostIds,
        string Disposition,
        string TriageNote,
        Ticket UpdatedTicket);

}
