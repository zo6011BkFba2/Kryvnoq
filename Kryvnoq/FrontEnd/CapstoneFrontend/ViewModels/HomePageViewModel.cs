using CapstoneFrontend.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace CapstoneFrontend.ViewModels
{
    public partial class HomePageViewModel: ViewModelBase
    {
        private string _priorityFilter = "All";
        private string _sortMode = "None";

        // Will later be updated to reflect imported data
        // CURRENTLY just for showcase ONLY 
        private readonly List<Ticket> _allTickets = new()
        {
            new("000", "A", "High",   "Oct 5"),
            new("001", "B", "Low",    "Dec 5"),
            new("002", "C", "High",   "Jan 5"),
            new("003", "D", "Low",    "Nov 5"),
            new("004", "E", "Medium", "Aug 5"),
            new("005", "F", "Medium", "Aug 10"),
            new("006", "G", "Medium", "Dec 5"),
            new("007", "H", "Low",    "Dec 5"),
            new("009", "I", "Medium", "Aug 5"),
            new("010", "J", "High",   "Dec 16"),
            new("011", "K", "Low",    "Dec 9"),
            new("012", "L", "Low",    "Dec 5"),
            new("013", "M", "Medium", "Dec 5"),
            new("014", "N", "Medium", "Aug 31"),
            new("015", "O", "High",   "Dec 5"),
            new("016", "P", "High",   "Dec 5"),
            new("017", "Q", "Low",    "Dec 5"),
            new("018", "R", "Medium", "Dec 5"),
            new("019", "S", "Low",    "Dec 5"),
            new("020", "T", "High",   "Dec 5"),
        };


        // Filter System for Home Page
        public ObservableCollection<Ticket> Tickets { get; } = new();

        public HomePageViewModel()
        {
            ApplyFilters();
        }

        [RelayCommand]
        private void SetPriority(string priority)
        {
            _priorityFilter = priority;
            ApplyFilters();
        }

        [RelayCommand]
        private void SetSort(string mode)
        {
            _sortMode = mode;
            ApplyFilters();
        }

        [RelayCommand]
        private void ResetFilters()
        {
            _priorityFilter = "All";
            _sortMode = "None";
            ApplyFilters();
            SearchText = "";
        }

        [ObservableProperty]
        private string _searchText = "";
        partial void OnSearchTextChanged(string value) => ApplyFilters();

        private void ApplyFilters()
        {
            IEnumerable<Ticket> query = _allTickets;

            var search = SearchText?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(t =>
                    (t.Id?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (t.Title?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (t.Priority?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (t.Date?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            if (_priorityFilter != "All")
                query = query.Where(t => string.Equals(t.Priority, _priorityFilter,
                                                       StringComparison.OrdinalIgnoreCase));

            query = _sortMode switch
            {
                "TitleAsc" => query.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase),
                "TitleDesc" => query.OrderByDescending(t => t.Title, StringComparer.OrdinalIgnoreCase),
                "DateNewest" => query.OrderByDescending(t => ParseDate(t.Date)),
                "DateOldest" => query.OrderBy(t => ParseDate(t.Date)),
                _ => query
            };

            Tickets.Clear();
            foreach (var t in query)
                Tickets.Add(t);
        }

        // Changes string date into filterable date
        private static DateTime ParseDate(string? text)
        {
            return DateTime.TryParseExact(text, new[] { "MMM d", "MMM dd" },
                       CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d
                : DateTime.MinValue;
        }

    }
}
