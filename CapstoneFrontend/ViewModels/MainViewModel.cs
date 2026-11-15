using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CapstoneFrontend.Services;

namespace CapstoneFrontend.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public HomePageViewModel HomeVm { get; }
    public InfomationPageViewModel InformationVm { get; }
    public ExercisesPageViewModel ExercisesVm { get; }
    public SettingsPageViewModel SettingsVm { get; }

    public MainViewModel() : this(ApiClient.CreateDefault())
    {
    }

    public MainViewModel(ApiClient apiClient)
    {
        SettingsVm = new SettingsPageViewModel(apiClient);
        HomeVm = new HomePageViewModel(apiClient, SettingsVm);
        InformationVm = new InfomationPageViewModel(apiClient);
        ExercisesVm = new ExercisesPageViewModel(apiClient, SettingsVm);
        HomeVm.ViewRelatedTutorialsRequested += ticket =>
        {
            InformationVm.ShowRelatedTutorials(ticket);
            CurrentPage = "Information";
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(IsInformation), nameof(IsExercises), nameof(IsSettings))]
    private string currentPage = "Home";

    [RelayCommand]
    private void Navigate(string page) => CurrentPage = page;

    public bool IsHome => CurrentPage == "Home";
    public bool IsInformation => CurrentPage == "Information";
    public bool IsExercises => CurrentPage == "Exercises";
    public bool IsSettings => CurrentPage == "Settings";
}
