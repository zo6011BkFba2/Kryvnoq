using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CapstoneFrontend.Services;

namespace CapstoneFrontend.ViewModels;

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
    public MainViewModel(ApiClient apiClient)
    {
        SettingsVm = new SettingsPageViewModel(apiClient);
        InformationVm = new InfomationPageViewModel(apiClient);
        HomeVm = new HomePageViewModel(apiClient, SettingsVm, InformationVm);
        ExercisesVm = new ExercisesPageViewModel(apiClient, SettingsVm, InformationVm);
        SettingsVm.HomePage = HomeVm;
        // Keep the cross-tab shortcut here so Home remains independent of the Information page implementation.
        HomeVm.ViewRelatedTutorialsRequested += ticket =>
        {
            InformationVm.ShowRelatedTutorials(ticket);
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
