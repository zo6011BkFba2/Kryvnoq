using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CapstoneFrontend.ViewModels

{
    public partial class SettingsPageViewModel : ViewModelBase
    {
        public List<string> Theme { get; } = new() { "System", "Light", "Dark" };
        public List<string> Filter { get; } = new() { "None", "Title A to Z", "Title Z to A", "Date newest first", "Date oldest first" };
        public List<string> Priority { get; } = new() { "All", "High", "Medium", "Low" };
        public List<string> DateFormat { get; } = new() { "Dec 5", "12/05/2026" };
        public List<string> Density { get; } = new() { "Comfortable", "Compact" };
        public List<string> Difficulty { get; } = new() { "Beginner", "Intermediate", "Advanced" };

        // Appearance
        [ObservableProperty] private string _selectedTheme = "System";
        [ObservableProperty] private string _selectedDensity = "Comfortable";

        // Ticket list defaults
        [ObservableProperty] private string _defaultSort = "None";
        [ObservableProperty] private string _defaultPriorityFilter = "All";
        [ObservableProperty] private string _selectedDateFormat = "Dec 5";

        // Chat assistant
        [ObservableProperty] private bool _chatAssistantEnabled = true;
        [ObservableProperty] private bool _chatLinksToInformation = true;

        // Exercises
        [ObservableProperty] private string _selectedDifficulty = "Beginner";
        [ObservableProperty] private bool _showHints = true;

        // About
        public string AppVersion { get; } =
            Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

        [RelayCommand]
        private void ResetProgress()
        {
            // Clears saved progress in the exercises
            // Will be updated upon exercise implemenation
        }

        [RelayCommand]
        private void ResetToDefaults()
        {
            SelectedTheme = "System";
            SelectedDensity = "Comfortable";
            DefaultSort = "None";
            DefaultPriorityFilter = "All";
            SelectedDateFormat = "Dec 5";
            ChatAssistantEnabled = true;
            ChatLinksToInformation = true;
            SelectedDifficulty = "Beginner";
            ShowHints = true;
        }
    }
}
