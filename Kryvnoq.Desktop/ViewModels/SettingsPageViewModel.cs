using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Kryvnoq.Desktop.Services;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Kryvnoq.Desktop.ViewModels

{
    // Settings are persisted locally, then observed by page view models so user defaults apply consistently across tabs.
    public partial class SettingsPageViewModel : ViewModelBase
    {
        // Keep semantic colors centralized so light, dark, and system palettes preserve readable contrast consistently.
        private static readonly Dictionary<string, (string Light, string Dark)> ThemePalette = new()
        {
            ["AppWindowBrush"] = ("#F4F6FB", "#0B0F19"),
            ["AppSurfaceBrush"] = ("#FFFFFF", "#111827"),
            ["AppPanelBrush"] = ("#EEF2F7", "#0F172A"),
            ["AppInsetBrush"] = ("#E2E8F0", "#1E293B"),
            ["AppBorderBrush"] = ("#CBD5E1", "#263244"),
            ["AppSubtleBorderBrush"] = ("#E2E8F0", "#1E293B"),
            ["AppTextBrush"] = ("#0F172A", "#F8FAFC"),
            ["AppMutedTextBrush"] = ("#475569", "#94A3B8"),
            ["AppErrorBrush"] = ("#B42318", "#FDA4AF"),
            ["AppSeverityCriticalBrush"] = ("#B91C1C", "#F87171"),
            ["AppSeverityHighBrush"] = ("#C2410C", "#FB923C"),
            ["AppSeverityMediumBrush"] = ("#854D0E", "#FACC15"),
            ["AppSeverityLowBrush"] = ("#15803D", "#4ADE80"),
            ["AppSeverityCriticalTintBrush"] = ("#FEE2E2", "#3B1519"),
            ["AppSeverityHighTintBrush"] = ("#FFEDD5", "#3B2012"),
            ["AppSeverityMediumTintBrush"] = ("#FEF9C3", "#362B12"),
            ["AppSeverityLowTintBrush"] = ("#DCFCE7", "#133322"),
            ["AppInfoTintBrush"] = ("#E0F2FE", "#132B3E"),
            ["AppMixedTintBrush"] = ("#EDE9FE", "#271D45"),
            ["AppMixedBrush"] = ("#7C3AED", "#A78BFA"),
            ["AppNeutralTintBrush"] = ("#E2E8F0", "#1E293B"),
            ["AppFocusBrush"] = ("#2563EB", "#38BDF8"),
            ["AppSelectionBrush"] = ("#DBEAFE", "#1E3A5F"),
            ["AppWarningBrush"] = ("#FEF3C7", "#3C341A"),
            ["AppWarningBorderBrush"] = ("#D97706", "#8C751E"),
            ["AppChatBubbleBrush"] = ("#E2E8F0", "#1E293B"),
            ["AppChatBubbleTextBrush"] = ("#0F172A", "#E2E8F0"),
            ["AppChatUserBubbleBrush"] = ("#2563EB", "#2563EB"),
            ["AppChatUserTextBrush"] = ("#FFFFFF", "#FFFFFF"),
            ["AppAvatarBrush"] = ("#CBD5E1", "#334155")
        };

        private readonly ApiClient _apiClient;
        private readonly string _localDataDirectory;
        // These lists are binding sources; the API still validates server-owned values such as exercise difficulty.
        public List<string> Theme { get; } = new() { "System", "Light", "Dark" };
        public List<string> Filter { get; } = new()
        {
            "Newest first", "ID low to high", "ID high to low", "Title A to Z", "Title Z to A",
            "Severity low to high", "Severity high to low", "Status A to Z", "Status Z to A",
            "Host A to Z", "Host Z to A", "Affected hosts low to high", "Affected hosts high to low", "CVE A to Z", "CVE Z to A",
            "Plugin ID low to high", "Plugin ID high to low"
        };
        public List<string> Priority { get; } = new() { "All", "Severe", "High", "Medium", "Low", "Info", "Unknown" };
        public List<string> Status { get; } = new() { "Active", "Remediated", "False Positive", "Accepted Risk", "Resolved", "All" };
        public List<string> Density { get; } = new() { "Comfortable", "Compact" };
        public List<string> Difficulty { get; } = new() { "Beginner", "Intermediate", "Advanced" };

        // Appearance
        [ObservableProperty] private string _selectedTheme = "System";
        [ObservableProperty] private string _selectedDensity = "Comfortable";

        // Ticket list defaults
        [ObservableProperty] private string _defaultSort = "Severity high to low";
        [ObservableProperty] private string _defaultPriorityFilter = "All";
        [ObservableProperty] private string _defaultStatusFilter = "All";
        [ObservableProperty] private bool _autoOpenInspectorOnSelect = true;
        [ObservableProperty] private bool _switchToInspectorTabOnSelect;

        // Chat assistant
        [ObservableProperty] private bool _chatAssistantEnabled = true;
        [ObservableProperty] private bool _chatUsesSelectedVulnerability = true;

        // Exercises
        [ObservableProperty] private string _selectedDifficulty = "Beginner";
        [ObservableProperty] private bool _showHints = true;

        [ObservableProperty] private string _statusMessage = "";
        [ObservableProperty] private bool _isClearConfirmationPending;
        private bool _isClearPracticeModulesConfirmationPending;
        [ObservableProperty] private bool _isDeveloperToolsVisible;
        [ObservableProperty] private bool _isDeveloperActionBusy;
        [ObservableProperty] private string _developerDataStatus = "";
        public bool IsStatusMessageVisible => !string.IsNullOrWhiteSpace(StatusMessage);
        public bool IsDeveloperDataStatusVisible => !string.IsNullOrWhiteSpace(DeveloperDataStatus);
        public bool IsDeveloperDataStatusOutsideVisible => IsDeveloperDataStatusVisible && !IsDeveloperToolsVisible;

        private HomePageViewModel? _homePage;
        public HomePageViewModel? HomePage
        {
            get => _homePage;
            set => SetProperty(ref _homePage, value);
        }

        // Hide the initial action while confirmation is open to reduce accidental double-submission.
        public bool ShowClearActions => !IsClearConfirmationPending;
        public bool IsClearPracticeModulesConfirmationPending
        {
            get => _isClearPracticeModulesConfirmationPending;
            private set
            {
                if (SetProperty(ref _isClearPracticeModulesConfirmationPending, value))
                    OnPropertyChanged(nameof(ShowClearPracticeModulesActions));
            }
        }

        // Pages subscribe to these events rather than making Settings depend on particular view models.
        public event EventHandler? DataCleared;
        public event EventHandler? TrainingContentChanged;
        public event EventHandler? ExerciseProgressResetRequested;
        public event EventHandler? DeveloperDataChanged;

        partial void OnIsClearConfirmationPendingChanged(bool value) => OnPropertyChanged(nameof(ShowClearActions));
        partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(IsStatusMessageVisible));
        partial void OnDeveloperDataStatusChanged(string value)
        {
            OnPropertyChanged(nameof(IsDeveloperDataStatusVisible));
            OnPropertyChanged(nameof(IsDeveloperDataStatusOutsideVisible));
        }
        partial void OnIsDeveloperToolsVisibleChanged(bool value) => OnPropertyChanged(nameof(IsDeveloperDataStatusOutsideVisible));

        public bool ShowClearPracticeModulesActions => !IsClearPracticeModulesConfirmationPending;

        public SettingsPageViewModel() : this(ApiClient.CreateDefault())
        {
        }

        [RelayCommand]
        private void RequestClearPracticeModules() => IsClearPracticeModulesConfirmationPending = true;

        [RelayCommand]
        private void CancelClearPracticeModules() => IsClearPracticeModulesConfirmationPending = false;

        [RelayCommand]
        private async Task ConfirmClearPracticeModulesAsync()
        {
            StatusMessage = "Deleting all training modules...";
            try
            {
                var (exercises, tutorials) = await _apiClient.ClearTrainingModulesAsync();
                StatusMessage = $"Deleted {exercises} practice exercises and {tutorials} reference guides.";
                TrainingContentChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Could not delete training modules: {ex.Message}";
            }
            finally
            {
                IsClearPracticeModulesConfirmationPending = false;
            }
        }

        // Settings storage remains per-user local state; only destructive data actions call the API.
        public SettingsPageViewModel(ApiClient apiClient, string? localDataDirectory = null)
        {
            _apiClient = apiClient;
            _localDataDirectory = localDataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kryvnoq");
            LoadSettings();
            ApplyTheme();
            ApplyDensity();
            if (Application.Current is { } application)
                application.ActualThemeVariantChanged += OnActualThemeVariantChanged;
            PropertyChanged += OnSettingChanged;
        }

        // About
        public string AppVersion { get; } =
            Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        // Exports and backups share one save flow so directory creation and error reporting remain consistent.
        [RelayCommand]
        private async Task ExportVulnerabilitiesAsync()
        {
            await SaveApiFileAsync("Exporting vulnerability CSV...", "kryvnoq-vulnerabilities.csv",
                () => _apiClient.ExportVulnerabilitiesAsync());
        }

        [RelayCommand]
        private async Task BackupDatabaseAsync()
        {
            await SaveApiFileAsync("Creating SQLite backup...", "kryvnoq-backup.db",
                () => _apiClient.DownloadDatabaseBackupAsync());
        }

        [RelayCommand]
        private void RequestClearVulnerabilities() => IsClearConfirmationPending = true;

        [RelayCommand]
        private void CancelClearVulnerabilities() => IsClearConfirmationPending = false;

        // Notify Home only after the API confirms deletion so a failed request never looks like a successful refresh.
        [RelayCommand]
        private async Task ConfirmClearVulnerabilitiesAsync()
        {
            StatusMessage = "Clearing vulnerabilities...";
            try
            {
                var count = await _apiClient.ClearVulnerabilitiesAsync();
                StatusMessage = $"Cleared {count} vulnerabilities.";
                DataCleared?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Could not clear vulnerabilities: {ex.Message}";
            }
            finally
            {
                IsClearConfirmationPending = false;
            }
        }

        public Task RefreshDeveloperToolsAsync() => LoadDeveloperToolsAsync();

        private async Task SaveApiFileAsync(string progressMessage, string fileName, Func<Task<byte[]>> download)
        {
            StatusMessage = progressMessage;
            try
            {
                var bytes = await download();
                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Kryvnoq");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, fileName);
                await File.WriteAllBytesAsync(path, bytes);
                StatusMessage = $"Saved to {path}";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Could not save {fileName}: {ex.Message}";
            }
        }

        [RelayCommand]
        private void ResetProgress()
        {
            ExerciseProgressResetRequested?.Invoke(this, EventArgs.Empty);
            StatusMessage = "Exercise progress reset.";
        }

        [RelayCommand]
        private async Task ResetTrainingCatalogAsync()
        {
            IsDeveloperActionBusy = true;
            DeveloperDataStatus = "Resetting tutorials and exercises...";
            try
            {
                await _apiClient.ResetTrainingCatalogAsync();
                DeveloperDataStatus = "Training catalog reset to the default OWASP modules.";
                DeveloperDataChanged?.Invoke(this, EventArgs.Empty);
                await LoadDeveloperToolsAsync();
            }
            catch (Exception ex)
            {
                DeveloperDataStatus = $"Could not reset the training catalog: {ex.Message}";
            }
            finally
            {
                IsDeveloperActionBusy = false;
            }
        }

        [RelayCommand]
        private async Task LoadSampleScanFindingsAsync()
        {
            IsDeveloperActionBusy = true;
            DeveloperDataStatus = "Loading sample scan findings...";
            try
            {
                await _apiClient.SeedSampleScanAsync();
                DeveloperDataStatus = "Sample findings loaded. They are marked DEMO DATA.";
                DeveloperDataChanged?.Invoke(this, EventArgs.Empty);
                await LoadDeveloperToolsAsync();
            }
            catch (Exception ex)
            {
                DeveloperDataStatus = $"Could not load sample scan findings: {ex.Message}";
            }
            finally
            {
                IsDeveloperActionBusy = false;
            }
        }

        private async Task LoadDeveloperToolsAsync()
        {
            try
            {
                var counts = await _apiClient.GetDevToolsCountsAsync();
                IsDeveloperToolsVisible = counts.IsDevelopment;
                if (counts.IsDevelopment &&
                    (string.IsNullOrWhiteSpace(DeveloperDataStatus) ||
                     DeveloperDataStatus.StartsWith("Developer data tools unavailable", StringComparison.Ordinal)))
                    DeveloperDataStatus = $"Development API · {counts.TutorialCount} tutorials · {counts.ExerciseCount} exercises · {counts.VulnerabilityCount} findings";
            }
            catch (Exception ex)
            {
                IsDeveloperToolsVisible = false;
                DeveloperDataStatus = $"Developer data tools unavailable: {ex.Message}";
            }
        }

        // Assign through observable properties so active pages and the persisted snapshot update through normal notifications.
        [RelayCommand]
        private void ResetToDefaults()
        {
            SelectedTheme = "System";
            SelectedDensity = "Comfortable";
            DefaultSort = "Severity high to low";
            DefaultPriorityFilter = "All";
            DefaultStatusFilter = "All";
            AutoOpenInspectorOnSelect = true;
            SwitchToInspectorTabOnSelect = false;
            ChatAssistantEnabled = true;
            ChatUsesSelectedVulnerability = true;
            SelectedDifficulty = "Beginner";
            ShowHints = true;
            StatusMessage = "Settings restored to defaults.";
        }

        private void OnSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SelectedTheme))
                ApplyTheme();
            else if (e.PropertyName == nameof(SelectedDensity))
                ApplyDensity();

            if (e.PropertyName is nameof(SelectedTheme) or nameof(SelectedDensity) or nameof(DefaultSort) or
                nameof(DefaultPriorityFilter) or nameof(DefaultStatusFilter) or nameof(AutoOpenInspectorOnSelect) or
                nameof(SwitchToInspectorTabOnSelect) or nameof(ChatAssistantEnabled) or
                nameof(ChatUsesSelectedVulnerability) or nameof(SelectedDifficulty) or nameof(ShowHints))
                SaveSettings();
        }

        private void ApplyDensity()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(ApplyDensity);
                return;
            }

            if (Application.Current is not { } application)
                return;

            var compact = SelectedDensity == "Compact";
            application.Resources["AppCardPadding"] = compact ? new Thickness(12, 8) : new Thickness(18, 14);
            application.Resources["AppTicketRowPadding"] = compact ? new Thickness(8, 4) : new Thickness(10, 11);
            application.Resources["AppBadgePadding"] = compact ? new Thickness(6, 1) : new Thickness(8, 3);
            application.Resources["AppModuleItemPadding"] = compact ? new Thickness(8, 5) : new Thickness(10, 9);
            application.Resources["AppGridCardMargin"] = compact ? new Thickness(2) : new Thickness(4);
            application.Resources["AppRowFontSize"] = compact ? 12d : 13.5d;
            application.Resources["AppBadgeFontSize"] = compact ? 11d : 12d;
        }

        private void ApplyTheme()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(ApplyTheme);
                return;
            }

            var theme = SelectedTheme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
            if (Application.Current is { } application)
            {
                application.RequestedThemeVariant = theme;
                var useDarkPalette = SelectedTheme == "Dark" ||
                                     (SelectedTheme == "System" && application.ActualThemeVariant == ThemeVariant.Dark);
                ApplyPalette(application, useDarkPalette);
            }
        }

        private void OnActualThemeVariantChanged(object? sender, EventArgs e)
        {
            if (SelectedTheme == "System" && Application.Current is { } application)
                ApplyPalette(application, application.ActualThemeVariant == ThemeVariant.Dark);
        }

        private static void ApplyPalette(Application application, bool useDarkPalette)
        {
            foreach (var (key, colors) in ThemePalette)
            {
                var color = Color.Parse(useDarkPalette ? colors.Dark : colors.Light);
                application.Resources[key] = new SolidColorBrush(color);
            }
        }

        private void LoadSettings()
        {
            try
            {
                var path = GetSettingsPath();
                if (!File.Exists(path))
                    return;

                var settings = JsonSerializer.Deserialize<SettingsSnapshot>(File.ReadAllText(path));
                if (settings is null)
                    return;

                SelectedTheme = settings.SelectedTheme;
                SelectedDensity = settings.SelectedDensity;
                DefaultSort = settings.DefaultSort;
                DefaultPriorityFilter = settings.DefaultPriorityFilter;
                DefaultStatusFilter = settings.DefaultStatusFilter;
                AutoOpenInspectorOnSelect = settings.AutoOpenInspectorOnSelect ?? true;
                SwitchToInspectorTabOnSelect = settings.SwitchToInspectorTabOnSelect ?? false;
                ChatAssistantEnabled = settings.ChatAssistantEnabled;
                ChatUsesSelectedVulnerability = settings.ChatUsesSelectedVulnerability;
                SelectedDifficulty = settings.SelectedDifficulty;
                ShowHints = settings.ShowHints;
            }
            catch (Exception ex)
            {
                StatusMessage = $"Could not load saved settings: {ex.Message}";
            }
        }

        private void SaveSettings()
        {
            try
            {
                var path = GetSettingsPath();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var settings = new SettingsSnapshot(
                    SelectedTheme,
                    SelectedDensity,
                    DefaultSort,
                    DefaultPriorityFilter,
                    DefaultStatusFilter,
                    AutoOpenInspectorOnSelect,
                    SwitchToInspectorTabOnSelect,
                    ChatAssistantEnabled,
                    ChatUsesSelectedVulnerability,
                    SelectedDifficulty,
                    ShowHints);
                File.WriteAllText(path, JsonSerializer.Serialize(settings));
                StatusMessage = "Settings saved locally.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Could not save settings: {ex.Message}";
            }
        }

        private string GetSettingsPath() => Path.Combine(_localDataDirectory, "settings.json");

        private sealed record SettingsSnapshot(
            string SelectedTheme,
            string SelectedDensity,
            string DefaultSort,
            string DefaultPriorityFilter,
            string DefaultStatusFilter,
            bool? AutoOpenInspectorOnSelect,
            bool? SwitchToInspectorTabOnSelect,
            bool ChatAssistantEnabled,
            bool ChatUsesSelectedVulnerability,
            string SelectedDifficulty,
            bool ShowHints);
    }
}
