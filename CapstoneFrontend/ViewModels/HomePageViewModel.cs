using CapstoneFrontend.Models;
using CapstoneFrontend.Services;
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

namespace CapstoneFrontend.ViewModels;

public partial class HomePageViewModel : ViewModelBase
{
    private readonly ApiClient _apiClient;
    private readonly SettingsPageViewModel _settings;
    private List<Ticket> _allTickets = [];
    private string _priorityFilter = "All";
    private string _sortMode = "newest";
    private string _statusFilter = "Active";
    private const int PageSize = 50;
    private const int MaxImportHistoryEntries = 3;
    private CancellationTokenSource? _searchDebounce;
    private CancellationTokenSource? _tutorialSearchDebounce;
    private CancellationTokenSource? _dashboardRefreshCancellation;
    private CancellationTokenSource? _tutorialLoadCancellation;
    private CancellationTokenSource? _chatCancellationSource;
    private int _independentBusyOperationCount;
    private List<ApiClient.TutorialDto> _allTutorials = [];
    private bool _tutorialsAscending = true;
    private string? _selectedScanPath;

    public ObservableCollection<Ticket> Tickets { get; } = [];
    public ObservableCollection<ApiClient.TutorialDto> Tutorials { get; } = [];
    public ObservableCollection<ChatMessage> ChatMessages { get; } = [];
    public ObservableCollection<ScanImportHistoryEntry> ImportHistory { get; } = [];
    public List<string> Dispositions { get; } = ["Active", "Remediated", "False Positive", "Accepted Risk", "Resolved"];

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
    private bool _isTutorialLoading;

    [ObservableProperty]
    private bool _isTutorialEmpty;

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
    private string _selectedDisposition = "Active";

    [ObservableProperty]
    private string _triageNote = "";

    [ObservableProperty]
    private int _page = 1;

    [ObservableProperty]
    private int _pageCount = 1;

    [ObservableProperty]
    private int _filteredCount;

    public bool IsListView => !IsGridView;
    public bool CanInteract => !IsBusy;
    public bool CanSendChat => !IsChatBusy && !string.IsNullOrWhiteSpace(ChatInput);
    public bool NoSelectedTicket => !HasSelectedTicket;
    public bool HasSelectedTutorial => SelectedTutorial is not null;
    public bool HasTutorialMatchNotice => !string.IsNullOrWhiteSpace(TutorialMatchNotice);
    public bool IsVulnerabilityContextAttached =>
        _settings.ChatUsesSelectedVulnerability &&
        SelectedTicket is { } ticket &&
        int.TryParse(ticket.Id, out _);
    public string TutorContextStatusText => IsVulnerabilityContextAttached
        ? "Finding context attached"
        : "No finding context";
    public string SelectedDescription => string.IsNullOrWhiteSpace(SelectedTicket?.Description)
        ? "No description supplied."
        : SelectedTicket.Description;
    public string SelectedEvidence => string.IsNullOrWhiteSpace(SelectedTicket?.Evidence)
        ? "No scan evidence supplied."
        : SelectedTicket.Evidence;
    public string SelectedRemediation => string.IsNullOrWhiteSpace(SelectedTicket?.Remediation)
        ? "No vendor remediation supplied"
        : SelectedTicket.Remediation;
    public string IdSortLabel => GetSortLabel("ID", "id");
    public string VulnerabilitySortLabel => GetSortLabel("Vulnerability", "title");
    public string SeveritySortLabel => GetSortLabel("Severity", "severity");
    public string StatusSortLabel => GetSortLabel("Status", "status");
    public string HostSortLabel => GetSortLabel("Host", "host");

    [ObservableProperty]
    private string _tutorialSearchText = "";

    [ObservableProperty]
    private string _tutorialTagFilter = "";

    [ObservableProperty]
    private ApiClient.TutorialDto? _selectedTutorial;

    [ObservableProperty]
    private string _tutorialErrorMessage = "";

    [ObservableProperty]
    private string _tutorialMatchNotice = "";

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

    public string ChatStatusMessage { get; private set; } = "";

    public HomePageViewModel(ApiClient apiClient, SettingsPageViewModel settings)
    {
        _apiClient = apiClient;
        _settings = settings;
        _priorityFilter = settings.DefaultPriorityFilter;
        _statusFilter = settings.DefaultStatusFilter;
        _sortMode = GetSortToken(settings.DefaultSort);
        IsChatVisible = settings.ChatAssistantEnabled;
        settings.PropertyChanged += OnSettingsChanged;
        settings.DataCleared += OnDataCleared;
        LoadChatHistory();
        LoadImportHistory();
        _ = RefreshAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = SearchDebouncedAsync();
    partial void OnSelectedTicketChanged(Ticket? value)
    {
        HasSelectedTicket = value is not null;
        SelectedDisposition = value?.Status switch
        {
            null or "Open" => "Active",
            "Active" => "Active",
            "Remediated" => "Remediated",
            "False Positive" => "False Positive",
            "Accepted Risk" => "Accepted Risk",
            "Resolved" => "Resolved",
            _ => "Active"
        };
        TriageNote = value?.TriageNote ?? "";
        OnPropertyChanged(nameof(SelectedDescription));
        OnPropertyChanged(nameof(SelectedEvidence));
        OnPropertyChanged(nameof(SelectedRemediation));
        OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
        OnPropertyChanged(nameof(TutorContextStatusText));
        _tutorialSearchDebounce?.Cancel();
        _ = LoadTutorialsAsync();
    }
    partial void OnSelectedTutorialChanged(ApiClient.TutorialDto? value) => OnPropertyChanged(nameof(HasSelectedTutorial));
    partial void OnTutorialSearchTextChanged(string value)
    {
        _tutorialLoadCancellation?.Cancel();
        _ = TutorialSearchDebouncedAsync();
    }
    partial void OnTutorialTagFilterChanged(string value)
    {
        _tutorialLoadCancellation?.Cancel();
        _ = TutorialSearchDebouncedAsync();
    }
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanInteract));
    partial void OnIsChatBusyChanged(bool value) => OnPropertyChanged(nameof(CanSendChat));
    partial void OnChatInputChanged(string value) => OnPropertyChanged(nameof(CanSendChat));
    partial void OnHasSelectedTicketChanged(bool value) => OnPropertyChanged(nameof(NoSelectedTicket));

    private void OnDataCleared(object? sender, EventArgs e)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var request = new CancellationTokenSource();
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
            if (ReferenceEquals(Interlocked.CompareExchange(ref _dashboardRefreshCancellation, null, request), request))
                IsBusy = _independentBusyOperationCount > 0;
            request.Dispose();
        }
    }

    private void BeginIndependentBusyOperation()
    {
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
    private void ToggleTutorialSort()
    {
        _tutorialsAscending = !_tutorialsAscending;
        UpdateTutorialsCollection();
    }

    [RelayCommand]
    private void SetViewMode(string mode)
    {
        IsGridView = string.Equals(mode, "Grid", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void ToggleChat()
    {
        IsChatExpanded = !IsChatExpanded;
    }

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
                                   int.TryParse(SelectedTicket?.Id, out var id) ? id : null;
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
            "StatusAsc" => "status-asc",
            "StatusDesc" => "status-desc",
            "HostAsc" => "host-asc",
            "HostDesc" => "host-desc",
            _ => "newest"
        };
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
            "status" => "status",
            "host" => "host",
            _ => null
        };
        if (key is null)
            return Task.CompletedTask;

        var ascending = !_sortMode.Equals($"{key}-asc", StringComparison.OrdinalIgnoreCase);
        _sortMode = $"{key}-{(ascending ? "asc" : "desc")}";
        return ApplySortAsync();
    }

    private async Task ApplySortAsync()
    {
        OnPropertyChanged(nameof(IdSortLabel));
        OnPropertyChanged(nameof(VulnerabilitySortLabel));
        OnPropertyChanged(nameof(SeveritySortLabel));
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
        if (SelectedTicket is null || !int.TryParse(SelectedTicket.Id, out var id))
            return;

        BeginIndependentBusyOperation();
        ErrorMessage = "";
        try
        {
            await _apiClient.UpdateVulnerabilityStatusAsync(id, SelectedDisposition, TriageNote);
            await RefreshAsync();
            StatusMessage = "Triage disposition and note saved.";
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

        _allTickets = summary.Vulnerabilities.Select(v => new Ticket(
            v.Id.ToString(),
            v.PluginName ?? v.Cve ?? (string.IsNullOrWhiteSpace(v.PluginId) ? "Unidentified finding" : $"Plugin {v.PluginId}"),
            v.PluginId,
            v.PluginName,
            v.Cve,
            v.Severity ?? "Unknown",
            v.Status ?? "Active",
            v.Host ?? "Unknown host",
            v.Description,
            v.Evidence,
            v.Remediation,
            v.TriageNote,
            GetTicketRowPadding())).ToList();

        Tickets.Clear();
        foreach (var ticket in _allTickets)
            Tickets.Add(ticket);
        IsEmpty = Tickets.Count == 0;

        var selectedTicketId = SelectedTicket?.Id;
        if (selectedTicketId is not null)
            SelectedTicket = Tickets.FirstOrDefault(ticket => ticket.Id == selectedTicketId);

        if (selectedTicketId is null)
            await LoadTutorialsAsync(cancellationToken);
    }

    private async Task TutorialSearchDebouncedAsync()
    {
        _tutorialSearchDebounce?.Cancel();
        _tutorialSearchDebounce?.Dispose();
        var debounce = _tutorialSearchDebounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(250, debounce.Token);
            await LoadTutorialsAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task LoadTutorialsAsync(CancellationToken cancellationToken = default)
    {
        var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previousRequest = Interlocked.Exchange(ref _tutorialLoadCancellation, request);
        previousRequest?.Cancel();
        IsTutorialLoading = true;
        try
        {
            var selectedCve = SelectedTicket?.Cve ?? "";
            var result = await _apiClient.GetTutorialsAsync(
                TutorialSearchText,
                TutorialTagFilter,
                selectedCve,
                SelectedTicket?.Priority ?? "",
                request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Volatile.Read(ref _tutorialLoadCancellation), request))
                return;

            _allTutorials = result.Tutorials;
            TutorialMatchNotice = result.MatchNotice ?? "";
            OnPropertyChanged(nameof(HasTutorialMatchNotice));
            TutorialErrorMessage = "";
            UpdateTutorialsCollection();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ReferenceEquals(Volatile.Read(ref _tutorialLoadCancellation), request))
        {
            TutorialErrorMessage = $"Could not load tutorials: {ex.Message}";
            _allTutorials = [];
            TutorialMatchNotice = "";
            OnPropertyChanged(nameof(HasTutorialMatchNotice));
            UpdateTutorialsCollection();
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _tutorialLoadCancellation, null, request), request))
                IsTutorialLoading = false;
            request.Dispose();
        }
    }

    private void UpdateTutorialsCollection()
    {
        var selectedId = SelectedTutorial?.Id;
        var ordered = _tutorialsAscending
            ? _allTutorials.OrderBy(tutorial => tutorial.Title, StringComparer.OrdinalIgnoreCase)
            : _allTutorials.OrderByDescending(tutorial => tutorial.Title, StringComparer.OrdinalIgnoreCase);

        Tutorials.Clear();
        foreach (var tutorial in ordered)
            Tutorials.Add(tutorial);
        IsTutorialEmpty = Tutorials.Count == 0;

        SelectedTutorial = selectedId is null
            ? Tutorials.FirstOrDefault()
            : Tutorials.FirstOrDefault(tutorial => tutorial.Id == selectedId) ?? Tutorials.FirstOrDefault();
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

    private static string GetChatHistoryPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Kryvnoq",
        "chat-history.json");

    private static string GetImportHistoryPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Kryvnoq",
        "import-history.json");

    public Thickness GetTicketRowPadding() => _settings.SelectedDensity == "Compact"
        ? new Thickness(0, 5)
        : new Thickness(0, 12);

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SettingsPageViewModel.SelectedDensity):
                for (var index = 0; index < Tickets.Count; index++)
                    Tickets[index] = Tickets[index] with { RowPadding = GetTicketRowPadding() };
                break;
            case nameof(SettingsPageViewModel.DefaultSort):
                _sortMode = GetSortToken(_settings.DefaultSort);
                OnPropertyChanged(nameof(IdSortLabel));
                OnPropertyChanged(nameof(VulnerabilitySortLabel));
                OnPropertyChanged(nameof(SeveritySortLabel));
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
                break;
            case nameof(SettingsPageViewModel.ChatUsesSelectedVulnerability):
                OnPropertyChanged(nameof(IsVulnerabilityContextAttached));
                OnPropertyChanged(nameof(TutorContextStatusText));
                break;
        }
    }

    private static string GetSortToken(string? sort) => sort switch
    {
        "Title A to Z" => "title-asc",
        "Title Z to A" => "title-desc",
        "Host A to Z" => "host-asc",
        "Host Z to A" => "host-desc",
        _ => "newest"
    };

    private string GetSortLabel(string label, string key)
    {
        if (!_sortMode.StartsWith($"{key}-", StringComparison.OrdinalIgnoreCase))
            return label;

        var direction = _sortMode.EndsWith("-asc", StringComparison.OrdinalIgnoreCase) ? "▲" : "▼";
        return $"{label} {direction}";
    }

}
