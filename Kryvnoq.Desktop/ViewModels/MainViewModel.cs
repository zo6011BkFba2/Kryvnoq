using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kryvnoq.Desktop.Services;
using System.IO;
using System.Threading.Tasks;

namespace Kryvnoq.Desktop.ViewModels;

// The shell is the only owner of tab switching, which lets each page keep state without knowing its siblings.
public partial class MainViewModel : ViewModelBase
{
    // Page state is constructed once and retained while the user moves between tabs.
    public HomePageViewModel HomeVm { get; }
    public InfomationPageViewModel InformationVm { get; }
    public ExercisesPageViewModel ExercisesVm { get; }
    public SettingsPageViewModel SettingsVm { get; }

    public MainViewModel() : this(ApiClient.CreateDefault())
    {
    }

    // Sharing one client keeps the base URL and transport behavior identical on every tab.
    public MainViewModel(ApiClient apiClient, string? localDataDirectory = null)
    {
        localDataDirectory ??= Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Kryvnoq");
        SettingsVm = new SettingsPageViewModel(apiClient, localDataDirectory);
        _ = SettingsVm.RefreshDeveloperToolsAsync();
        InformationVm = new InfomationPageViewModel(apiClient, Path.Combine(localDataDirectory, "notes.txt"));
        HomeVm = new HomePageViewModel(apiClient, SettingsVm, InformationVm, localDataDirectory);
        ExercisesVm = new ExercisesPageViewModel(apiClient, SettingsVm, InformationVm, localDataDirectory);
        SettingsVm.HomePage = HomeVm;
        SettingsVm.DeveloperDataChanged += OnDeveloperDataChanged;
        SettingsVm.TrainingContentChanged += OnTrainingContentChanged;
        // Keep the cross-tab shortcut here so Home remains independent of the Information page implementation.
        HomeVm.ViewRelatedTutorialsRequested += async ticket =>
        {
            CurrentPage = "Exercises";
            await ExercisesVm.OpenRelatedLearningAsync(ticket);
        };
        HomeVm.GeneratedTrainingModule += OnGeneratedTrainingModule;
    }

    private void OnDeveloperDataChanged(object? sender, System.EventArgs e) => _ = RefreshDeveloperDataAsync();

    private async void OnGeneratedTrainingModule(int tutorialId)
    {
        await ExercisesVm.ReloadAndSelectModuleAsync(tutorialId);
        CurrentPage = "Exercises";
    }

    private async void OnTrainingContentChanged(object? sender, System.EventArgs e)
    {
        await ExercisesVm.ReloadContentAsync();
        await HomeVm.RefreshRelatedLearningPreviewAsync();
    }

    private async Task RefreshDeveloperDataAsync()
    {
        await ExercisesVm.ReloadContentAsync();
        await HomeVm.RefreshCommand.ExecuteAsync(null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(IsInformation), nameof(IsExercises), nameof(IsSettings))]
    private string currentPage = "Home";

    // Navigation parameters come from the fixed tab set in MainWindow.axaml.
    [RelayCommand]
    private void Navigate(string page) => CurrentPage = page;

    public bool IsHome => CurrentPage == "Home";
    public bool IsInformation => CurrentPage == "Information";
    public bool IsExercises => CurrentPage == "Exercises";
    public bool IsSettings => CurrentPage == "Settings";
}
