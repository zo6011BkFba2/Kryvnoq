using CapstoneFrontend.Models;
using CapstoneFrontend.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace CapstoneFrontend.ViewModels;

public partial class HomePageViewModel : ViewModelBase
{
    private readonly ApiClient _apiClient;
    private List<Ticket> _allTickets = [];
    private string _priorityFilter = "All";
    private string _sortMode = "None";

    public ObservableCollection<Ticket> Tickets { get; } = [];

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _severeCount;

    [ObservableProperty]
    private int _highCount;

    [ObservableProperty]
    private int _mediumCount;

    [ObservableProperty]
    private int _lowCount;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _errorMessage = "";

    [ObservableProperty]
    private string _statusMessage = "";

    public HomePageViewModel(ApiClient apiClient)
    {
        _apiClient = apiClient;
        _ = RefreshAsync();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Loading dashboard...";
        try
        {
            await LoadDashboardAsync();
            StatusMessage = $"Loaded {TotalCount} vulnerabilities.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not load dashboard data: {ex.Message}";
            StatusMessage = "";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UploadScanAsync(string filePath)
    {
        if (IsBusy || string.IsNullOrWhiteSpace(filePath))
            return;

        IsBusy = true;
        ErrorMessage = "";
        StatusMessage = "Uploading scan...";
        try
        {
            var imported = await _apiClient.UploadScanAsync(filePath);
            await LoadDashboardAsync();
            StatusMessage = $"Imported {imported} vulnerabilities.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Could not upload scan: {ex.Message}";
            StatusMessage = "";
        }
        finally
        {
            IsBusy = false;
        }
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
        SearchText = "";
        ApplyFilters();
    }

    private async Task LoadDashboardAsync()
    {
        var summary = await _apiClient.GetDashboardSummaryAsync();
        TotalCount = summary.Counts.Total;
        SevereCount = summary.Counts.Severe;
        HighCount = summary.Counts.High;
        MediumCount = summary.Counts.Medium;
        LowCount = summary.Counts.Low;

        _allTickets = summary.Vulnerabilities.Select(v => new Ticket(
            v.Id.ToString(),
            v.Cve ?? v.Mitigation ?? "Unidentified vulnerability",
            v.Severity ?? "Unknown",
            v.Status ?? "Open",
            v.Host ?? "Unknown host")).ToList();

        ApplyFilters();
    }

    private void ApplyFilters()
    {
        IEnumerable<Ticket> query = _allTickets;
        var search = SearchText?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(t =>
                t.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                t.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                t.Priority.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                t.Status.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                t.Host.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        if (_priorityFilter != "All")
            query = query.Where(t => string.Equals(t.Priority, _priorityFilter, StringComparison.OrdinalIgnoreCase));

        query = _sortMode switch
        {
            "TitleAsc" => query.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase),
            "TitleDesc" => query.OrderByDescending(t => t.Title, StringComparer.OrdinalIgnoreCase),
            "HostAsc" => query.OrderBy(t => t.Host, StringComparer.OrdinalIgnoreCase),
            "HostDesc" => query.OrderByDescending(t => t.Host, StringComparer.OrdinalIgnoreCase),
            _ => query
        };

        Tickets.Clear();
        foreach (var ticket in query)
            Tickets.Add(ticket);
    }
}
