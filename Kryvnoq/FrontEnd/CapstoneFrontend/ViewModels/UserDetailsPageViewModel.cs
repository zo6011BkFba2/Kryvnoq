using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CapstoneFrontend.ViewModels

{
    public partial class UserDetailsPageViewModel : ViewModelBase
    {
        // Profile
        // Currently houses no data until sign in is set up
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Initials))]
        private string _displayName = "Account Name";

        [ObservableProperty] private string _email = "user@example.com";
        [ObservableProperty] private string _role = "RoleList(To be added)";

        public string Initials =>
            string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName.Trim()[0].ToString().ToUpper();

        // Password Reset
        // Will be updated when sign in is set up
        [ObservableProperty] private string _currentPassword = "";
        [ObservableProperty] private string _newPassword = "";
        [ObservableProperty] private string _confirmPassword = "";
        [ObservableProperty] private bool _twoFactorEnabled = false;

        // Activity 
        // Will be updated when sign in is set up
        [ObservableProperty] private string _memberSince = "TEMP";
        [ObservableProperty] private string _lastSignIn = "TEMP";
        [ObservableProperty] private int _exercisesCompleted = 0;

        [RelayCommand]
        private void SaveProfile()
        {
            // Will be updated when sign in is set up
            // Holds Display name
        }

        [RelayCommand]
        private void UpdatePassword()
        {
            // Will be updated when sign in is set up
            // Holds password updates
        }

        [RelayCommand]
        private void SignOut()
        {
            // Will be updated when sign in is set up
            // Logs the user out; returns them to sign in page
        }
    }
}
