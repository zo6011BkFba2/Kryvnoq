using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CapstoneFrontend.Services;

namespace CapstoneFrontend.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public HomePageViewModel HomeVm { get; }
    public InfomationPageViewModel InformationVm { get; } = new();
    public ExercisesPageViewModel ExercisesVm { get; }
    public SettingsPageViewModel SettingsVm { get; }
    public UserDetailsPageViewModel UserDetailsVm { get; } = new();

    public MainViewModel() : this(ApiClient.CreateDefault())
    {
    }

    public MainViewModel(ApiClient apiClient)
    {
        SettingsVm = new SettingsPageViewModel(apiClient);
        HomeVm = new HomePageViewModel(apiClient, SettingsVm);
        ExercisesVm = new ExercisesPageViewModel(SettingsVm);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(IsInformation), nameof(IsExercises), nameof(IsSettings), nameof(IsUserDetails))]
    private string currentPage = "Home";

    [RelayCommand]
    private void Navigate(string page) => CurrentPage = page;

    public bool IsHome => CurrentPage == "Home";
    public bool IsInformation => CurrentPage == "Information";
    public bool IsExercises => CurrentPage == "Exercises";
    public bool IsSettings => CurrentPage == "Settings";
    public bool IsUserDetails => CurrentPage == "UserDetails";

}
