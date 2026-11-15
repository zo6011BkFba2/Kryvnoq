using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using CapstoneFrontend.ViewModels;

namespace CapstoneFrontend.Views
{
    public partial class HomePage : UserControl
    {
        public HomePage()
        {
            InitializeComponent();
            SizeChanged += OnHomePageSizeChanged;
            KeyDown += OnHomeKeyDown;
            Focusable = true;
        }

        private void OnHomePageSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width <= 1100 && DataContext is HomePageViewModel viewModel)
                viewModel.IsChatExpanded = false;
        }

        private void OnInspectorToggleClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not HomePageViewModel viewModel)
                return;

            viewModel.ToggleInspectorCommand.Execute(null);
            if (viewModel.IsInspectorOpen)
                this.FindControl<Border>("InspectorDrawer")?.Focus();
            else
                this.FindControl<Button>("InspectorToggleButton")?.Focus();
        }

        private void OnHomeKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || DataContext is not HomePageViewModel viewModel)
                return;

            if (viewModel.IsInspectorOpen)
                viewModel.IsInspectorOpen = false;
            else if (viewModel.IsChatExpanded)
                viewModel.IsChatExpanded = false;
            else if (viewModel.IsGlobalNotesOpen)
                viewModel.IsGlobalNotesOpen = false;
            else
                return;

            this.FindControl<Button>("InspectorToggleButton")?.Focus();
            e.Handled = true;
        }

        private async void OnUploadScanClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not HomePageViewModel viewModel)
                return;

            try
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null)
                    return;

                var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Select a Nessus scan export",
                    AllowMultiple = false,
                    FileTypeFilter =
                    [
                        new FilePickerFileType("Nessus scan files")
                        {
                            Patterns = ["*.nessus", "*.xml", "*.csv"]
                        }
                    ]
                });

                if (files.Count == 0)
                    return;

                var filePath = files[0].TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    viewModel.ErrorMessage = "The selected file is not available as a local file.";
                    return;
                }

                viewModel.PreviewScanCommand.Execute(filePath);
            }
            catch (Exception ex)
            {
                viewModel.ErrorMessage = $"Could not select a scan file: {ex.Message}";
            }
        }
    }
}