using Kryvnoq.Desktop.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.ObjectModel;
using Kryvnoq.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Kryvnoq.Desktop.ViewModels
{
    // Keep references and tutorials together so the finding drawer can hand off context without duplicating matching rules in Home.
    public partial class InfomationPageViewModel : ViewModelBase
    {
        private static readonly List<OWASPItem> _owasp = new()
        {
            new("A01:2025", "Broken Access Control", "Restrictions on what authenticated users are allowed to do are missing or incorrectly enforced, allowing unauthorized access to data or actions."),
            new("A02:2025", "Security Misconfiguration", "Insecure defaults, incomplete configurations, unnecessary features, or poorly configured cloud and application settings expose the system to attack."),
            new("A03:2025", "Software Supply Chain Failures", "Weaknesses in dependencies, build and deployment processes, or software distribution can introduce compromised or vulnerable components."),
            new("A04:2025", "Cryptographic Failures", "Sensitive data is exposed when encryption is absent or incorrectly implemented, or when keys and other cryptographic protections are poorly managed."),
            new("A05:2025", "Injection", "Untrusted input is interpreted as commands or queries, allowing attackers to alter application behavior or access data."),
            new("A06:2025", "Insecure Design", "Security risks are not adequately addressed during requirements and design, leaving fundamental weaknesses that implementation fixes alone may not resolve."),
            new("A07:2025", "Authentication Failures", "Weak identity verification or session handling can let attackers impersonate users or take over accounts."),
            new("A08:2025", "Software or Data Integrity Failures", "The application trusts software updates, critical data, or serialized content without verifying its integrity and origin."),
            new("A09:2025", "Security Logging and Alerting Failures", "Insufficient logging, monitoring, or alerting makes attacks difficult to detect, investigate, and respond to in time."),
            new("A10:2025", "Mishandling of Exceptional Conditions", "Unexpected errors and unusual conditions are not handled safely, potentially causing insecure behavior, information disclosure, or service disruption."),
        };

        private readonly ApiClient _apiClient;
        private readonly string _notesPath;
        private readonly SemaphoreSlim _notesSaveSemaphore = new(1, 1);
        private CancellationTokenSource? _tutorialRequestCancellation;
        private CancellationTokenSource? _tutorialSearchDebounce;
        private bool _suppressTutorialSearchReload;
        private string? _relatedTutorialNotice;
        private CancellationTokenSource? _notesSaveCancellation;
        private string _notes = "";
        private string _notesSaveStatus = "";

        // The API owns relevance tiers; this collection displays those explanations rather than guessing matches in the client.
        public ObservableCollection<ApiClient.TutorialDto> Tutorials { get; } = [];
        public event EventHandler? TutorialsUpdated;
        // Static reference definitions are separate from persisted, user-managed tutorial content.
        public List<OWASPItem> OWASPTopTen => _owasp;
        // Interleave the source array so the two-column grid reads down each column in category order.
        public List<OWASPItem> OWASPGridOrder =>
            Enumerable.Range(0, 5)
                .SelectMany(i => new[] { _owasp[i], _owasp[i + 5] })
                .ToList();

        [ObservableProperty] private string _tutorialSearchText = "";
        [ObservableProperty] private string _tutorialCategoryFilter = "";
        [ObservableProperty] private string _tutorialCveFilter = "";
        [ObservableProperty] private ApiClient.TutorialDto? _selectedTutorial;
        [ObservableProperty] private bool _isTutorialLoading;
        [ObservableProperty] private bool _isTutorialManagementBusy;
        [ObservableProperty] private bool _isAddTutorialOpen;
        [ObservableProperty] private bool _isDeleteConfirmationPending;
        [ObservableProperty] private string _tutorialTitle = "";
        [ObservableProperty] private string _tutorialDescription = "";
        [ObservableProperty] private string _tutorialInstructions = "";
        [ObservableProperty] private string _tutorialTags = "";
        [ObservableProperty] private string _tutorialStatusMessage = "";
        [ObservableProperty] private string _tutorialErrorMessage = "";
        [ObservableProperty] private string _tutorialMatchNotice = "";

        // Bind an explicit empty state instead of leaving users to infer whether loading failed or no items matched.
        public bool HasTutorials => Tutorials.Count > 0;
        // Selection drives the detail panel and the destructive-action availability together.
        public bool HasSelectedTutorial => SelectedTutorial is not null;
        // A visible notice is important when the API falls back from an exact CVE to broader guidance.
        public bool HasTutorialMatchNotice => !string.IsNullOrWhiteSpace(TutorialMatchNotice);
        public bool CanDeleteTutorial => SelectedTutorial is not null;

        public InfomationPageViewModel() : this(ApiClient.CreateDefault())
        {
        }

        // The initial request lets Information remain useful even when entered without a related-finding shortcut.
        public InfomationPageViewModel(ApiClient apiClient, string? notesPath = null)
        {
            _apiClient = apiClient;
            _notesPath = notesPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kryvnoq", "notes.txt");
            _notes = LoadNotes(_notesPath);
            _ = LoadTutorialsAsync();
        }

        partial void OnTutorialSearchTextChanged(string value) => ScheduleTutorialSearch();
        partial void OnTutorialCategoryFilterChanged(string value) => ScheduleTutorialSearch();
        partial void OnTutorialCveFilterChanged(string value) => ScheduleTutorialSearch();
        partial void OnSelectedTutorialChanged(ApiClient.TutorialDto? value)
        {
            OnPropertyChanged(nameof(HasSelectedTutorial));
            OnPropertyChanged(nameof(CanDeleteTutorial));
        }

        // Keep both filters when available: exact CVE tags take priority, while category tags offer clearly labeled context.
        public void ShowRelatedTutorials(Ticket ticket)
        {
            _relatedTutorialNotice = null;
            _suppressTutorialSearchReload = true;
            TutorialSearchText = "";
            TutorialCveFilter = ticket.Cve ?? "";
            TutorialCategoryFilter = InferOwaspCategory(ticket.Title, ticket.Description, ticket.PluginName);
            _suppressTutorialSearchReload = false;
            if (string.IsNullOrWhiteSpace(TutorialCveFilter) && string.IsNullOrWhiteSpace(TutorialCategoryFilter))
                _relatedTutorialNotice = "No CVE or OWASP category was identified; showing general OWASP guidance.";
            _ = LoadTutorialsAsync();
        }

        private void ScheduleTutorialSearch()
        {
            if (_suppressTutorialSearchReload)
                return;

            // Cancel both the pending debounce and active request so only the newest filter can update the list.
            _tutorialRequestCancellation?.Cancel();
            _tutorialSearchDebounce?.Cancel();
            _tutorialSearchDebounce?.Dispose();
            var debounce = _tutorialSearchDebounce = new CancellationTokenSource();
            _ = DebounceTutorialSearchAsync(debounce);
        }

        private async Task DebounceTutorialSearchAsync(CancellationTokenSource debounce)
        {
            try
            {
                await Task.Delay(250, debounce.Token);
                await LoadTutorialsAsync();
            }
            catch (OperationCanceledException) when (debounce.IsCancellationRequested)
            {
            }
        }

        private async Task LoadTutorialsAsync(CancellationToken cancellationToken = default)
        {
            var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // Publish the replacement before cancellation; completion handlers check identity before mutating bound state.
            var previousRequest = Interlocked.Exchange(ref _tutorialRequestCancellation, request);
            previousRequest?.Cancel();
            IsTutorialLoading = true;
            TutorialErrorMessage = "";
            try
            {
                var result = await _apiClient.GetTutorialsAsync(
                    TutorialSearchText,
                    TutorialCategoryFilter,
                    TutorialCveFilter,
                    cancellationToken: request.Token);
                request.Token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(Volatile.Read(ref _tutorialRequestCancellation), request))
                    return;

                var selectedId = SelectedTutorial?.Id;
                Tutorials.Clear();
                foreach (var tutorial in result.Tutorials)
                    Tutorials.Add(tutorial);
                SelectedTutorial = selectedId is null
                    ? Tutorials.FirstOrDefault()
                    : Tutorials.FirstOrDefault(tutorial => tutorial.Id == selectedId) ?? Tutorials.FirstOrDefault();
                TutorialMatchNotice = _relatedTutorialNotice ?? result.MatchNotice ?? "";
                _relatedTutorialNotice = null;
                OnPropertyChanged(nameof(HasTutorials));
                OnPropertyChanged(nameof(HasTutorialMatchNotice));
                TutorialsUpdated?.Invoke(this, EventArgs.Empty);
                TutorialStatusMessage = $"Loaded {Tutorials.Count} tutorials.";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ReferenceEquals(Volatile.Read(ref _tutorialRequestCancellation), request))
            {
                Tutorials.Clear();
                SelectedTutorial = null;
                TutorialMatchNotice = "";
                OnPropertyChanged(nameof(HasTutorials));
                OnPropertyChanged(nameof(HasTutorialMatchNotice));
                TutorialsUpdated?.Invoke(this, EventArgs.Empty);
                TutorialErrorMessage = $"Could not load tutorials: {ex.Message}";
                TutorialStatusMessage = "";
            }
            finally
            {
                if (ReferenceEquals(Interlocked.CompareExchange(ref _tutorialRequestCancellation, null, request), request))
                    IsTutorialLoading = false;
                request.Dispose();
            }
        }

        [RelayCommand]
        private void BeginAddTutorial()
        {
            TutorialTitle = "";
            TutorialDescription = "";
            TutorialInstructions = "";
            TutorialTags = "";
            TutorialErrorMessage = "";
            IsAddTutorialOpen = true;
        }

        [RelayCommand]
        private void CancelAddTutorial() => IsAddTutorialOpen = false;

        // The API remains authoritative for validation because imported and manually entered tutorials share one contract.
        [RelayCommand]
        private async Task SaveTutorialAsync()
        {
            if (string.IsNullOrWhiteSpace(TutorialTitle))
            {
                TutorialErrorMessage = "Enter a title before saving the tutorial.";
                return;
            }

            IsTutorialManagementBusy = true;
            TutorialErrorMessage = "";
            try
            {
                await _apiClient.CreateTutorialAsync(new ApiClient.TutorialContentRequest
                {
                    Title = TutorialTitle,
                    Description = TutorialDescription,
                    StepByStepInstructions = TutorialInstructions,
                    RelationalTags = TutorialTags
                });
                IsAddTutorialOpen = false;
                TutorialStatusMessage = "Tutorial added.";
                await LoadTutorialsAsync();
            }
            catch (Exception ex)
            {
                TutorialErrorMessage = $"Could not add tutorial: {ex.Message}";
            }
            finally
            {
                IsTutorialManagementBusy = false;
            }
        }

        [RelayCommand]
        private void RequestDeleteTutorial()
        {
            if (SelectedTutorial is not null)
                IsDeleteConfirmationPending = true;
        }

        [RelayCommand]
        private void CancelDeleteTutorial() => IsDeleteConfirmationPending = false;

        // Explicit confirmation protects instructor-authored material from an accidental row-selection click.
        [RelayCommand]
        private async Task ConfirmDeleteTutorialAsync()
        {
            if (SelectedTutorial is not { } tutorial)
                return;

            IsTutorialManagementBusy = true;
            TutorialErrorMessage = "";
            try
            {
                await _apiClient.DeleteTutorialAsync(tutorial.Id);
                IsDeleteConfirmationPending = false;
                SelectedTutorial = null;
                TutorialStatusMessage = "Tutorial deleted.";
                await LoadTutorialsAsync();
            }
            catch (Exception ex)
            {
                TutorialErrorMessage = $"Could not delete tutorial: {ex.Message}";
            }
            finally
            {
                IsTutorialManagementBusy = false;
            }
        }

        // Refresh only after a successful API response so failed imports leave the current visible catalog intact.
        public async Task ImportTutorialsAsync(string filePath)
        {
            IsTutorialManagementBusy = true;
            TutorialErrorMessage = "";
            TutorialStatusMessage = "Importing tutorials...";
            try
            {
                var imported = await _apiClient.ImportTutorialsAsync(filePath);
                TutorialStatusMessage = $"Imported {imported} tutorials.";
                await LoadTutorialsAsync();
            }
            catch (Exception ex)
            {
                TutorialErrorMessage = $"Could not import tutorials: {ex.Message}";
                TutorialStatusMessage = "";
            }
            finally
            {
                IsTutorialManagementBusy = false;
            }
        }

        // The server provides the template so its examples cannot drift from validation rules.
        public Task<byte[]> DownloadTutorialImportTemplateAsync() => _apiClient.DownloadTutorialImportTemplateAsync();

        [RelayCommand]
        private void ClearTutorialFilters()
        {
            _relatedTutorialNotice = null;
            _suppressTutorialSearchReload = true;
            TutorialSearchText = "";
            TutorialCategoryFilter = "";
            TutorialCveFilter = "";
            _suppressTutorialSearchReload = false;
            _ = LoadTutorialsAsync();
        }

        public static string InferOwaspCategory(params string?[] values)
        {
            var text = string.Join(' ', values.Where(value => !string.IsNullOrWhiteSpace(value))).ToLowerInvariant();
            var categories = new (string Tag, string[] Keywords)[]
            {
                ("A01", ["access control", "authorization", "privilege", "permission", "idor"]),
                ("A02", ["misconfig", "configuration", "default setting", "hardening"]),
                ("A03", ["supply chain", "dependency", "third-party component", "outdated library"]),
                ("A04", ["crypt", "encryption", "certificate", "tls", "sensitive data"]),
                ("A05", ["injection", "sql", "command execution", "cross-site scripting", "input validation"]),
                ("A06", ["insecure design", "security design", "trust boundary"]),
                ("A07", ["authentication", "credential", "login", "session management"]),
                ("A08", ["integrity", "signature", "software update", "deserialization"]),
                ("A09", ["logging", "monitoring", "audit trail"]),
                ("A10", ["exception", "error handling", "failure condition"])
            };

            return categories.FirstOrDefault(category => category.Keywords.Any(keyword =>
                text.Contains(keyword, StringComparison.Ordinal))).Tag ?? "";
        }

        public string Notes
        {
            get => _notes;
            set
            {
                if (SetProperty(ref _notes, value))
                    ScheduleNotesSave(value);
            }
        }

        public string NotesSaveStatus
        {
            get => _notesSaveStatus;
            private set => SetProperty(ref _notesSaveStatus, value);
        }

        private static string LoadNotes(string notesPath)
        {
            try { return File.Exists(notesPath) ? File.ReadAllText(notesPath) : string.Empty; }
            catch { return string.Empty; }
        }

        private void ScheduleNotesSave(string text)
        {
            var request = new CancellationTokenSource();
            // Debounce keystrokes and serialize writes so an older delayed save cannot replace newer note text.
            var previousRequest = Interlocked.Exchange(ref _notesSaveCancellation, request);
            previousRequest?.Cancel();
            NotesSaveStatus = "Saving...";
            _ = SaveNotesDebouncedAsync(text, request);
        }

        private async Task SaveNotesDebouncedAsync(string text, CancellationTokenSource request)
        {
            try
            {
                await Task.Delay(500, request.Token);
                await _notesSaveSemaphore.WaitAsync(request.Token);
                try
                {
                    if (!ReferenceEquals(Volatile.Read(ref _notesSaveCancellation), request))
                        return;

                    Directory.CreateDirectory(Path.GetDirectoryName(_notesPath)!);
                    await File.WriteAllTextAsync(_notesPath, text);
                }
                finally
                {
                    _notesSaveSemaphore.Release();
                }

                if (ReferenceEquals(Volatile.Read(ref _notesSaveCancellation), request))
                    NotesSaveStatus = "Saved";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ReferenceEquals(Volatile.Read(ref _notesSaveCancellation), request))
            {
                NotesSaveStatus = $"Could not save notes: {ex.Message}";
            }
            finally
            {
                Interlocked.CompareExchange(ref _notesSaveCancellation, null, request);
                request.Dispose();
            }
        }
    }
}
