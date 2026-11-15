using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kryvnoq.Desktop.Services;
using System.IO;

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
        InformationVm = new InfomationPageViewModel(apiClient, Path.Combine(localDataDirectory, "notes.txt"));
        HomeVm = new HomePageViewModel(apiClient, SettingsVm, InformationVm, localDataDirectory);
        ExercisesVm = new ExercisesPageViewModel(apiClient, SettingsVm, InformationVm, localDataDirectory);
        SettingsVm.HomePage = HomeVm;
        // Keep the cross-tab shortcut here so Home remains independent of the Information page implementation.
        HomeVm.ViewRelatedTutorialsRequested += ticket =>
        {
            ExercisesVm.OpenRelatedLearning(ticket);
            CurrentPage = "Exercises";
        };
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
