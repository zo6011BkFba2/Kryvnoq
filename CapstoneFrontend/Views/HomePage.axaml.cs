using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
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
        }

        private void OnHomePageSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width <= 1100 && DataContext is HomePageViewModel viewModel)
                viewModel.IsChatExpanded = false;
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