using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.VisualBasic;
using System.Runtime;

namespace CapstoneFrontend.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public SettingsPageViewModel SettingsVm { get; } = new();
    public UserDetailsPageViewModel UserDetailsVm { get; } = new();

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
