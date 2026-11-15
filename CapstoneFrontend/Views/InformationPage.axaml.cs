using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CapstoneFrontend.ViewModels;

namespace CapstoneFrontend.Views
{
    public partial class InformationPage : UserControl
    {
        public InformationPage()
        {
            InitializeComponent();
        }

        private async void OnImportTutorialsClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not InfomationPageViewModel viewModel)
                return;

            try
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null)
                    return;

                var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Import tutorials",
                    AllowMultiple = false,
                    FileTypeFilter =
                    [
                        new FilePickerFileType("Tutorial JSON or CSV") { Patterns = ["*.json", "*.csv"] }
                    ]
                });
                if (files.Count == 0)
                    return;

                var path = files[0].TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    viewModel.TutorialErrorMessage = "The selected file is not available as a local file.";
                    return;
                }

                await viewModel.ImportTutorialsAsync(path);
            }
            catch (Exception ex)
            {
                viewModel.TutorialErrorMessage = $"Could not select the tutorial file: {ex.Message}";
            }
        }

        private async void OnDownloadTutorialTemplateClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not InfomationPageViewModel viewModel)
                return;

            try
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null)
                    return;

                var destination = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save tutorial import template",
                    SuggestedFileName = "kryvnoq-tutorial-import-template.json",
                    FileTypeChoices =
                    [
                        new FilePickerFileType("JSON file") { Patterns = ["*.json"] }
                    ]
                });
                if (destination is null)
                    return;

                var bytes = await viewModel.DownloadTutorialImportTemplateAsync();
                await using var stream = await destination.OpenWriteAsync();
                await stream.WriteAsync(bytes);
                viewModel.TutorialStatusMessage = "Tutorial template saved.";
            }
            catch (Exception ex)
            {
                viewModel.TutorialErrorMessage = $"Could not save the tutorial template: {ex.Message}";
            }
        }
    }
}