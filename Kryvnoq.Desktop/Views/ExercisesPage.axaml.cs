using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Kryvnoq.Desktop.ViewModels;

namespace Kryvnoq.Desktop.Views
{
    public partial class ExercisesPage : UserControl
    {
        public ExercisesPage()
        {
            InitializeComponent();
        }

        private async void OnImportTutorialsClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not ExercisesPageViewModel viewModel)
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
                    FileTypeFilter = [new FilePickerFileType("Tutorial JSON or CSV") { Patterns = ["*.json", "*.csv"] }]
                });
                if (files.Count == 0)
                    return;

                var path = files[0].TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    viewModel.TutorialHubViewModel.TutorialErrorMessage = "The selected file is not available as a local file.";
                    return;
                }

                await viewModel.ImportTutorialsAsync(path);
            }
            catch (Exception ex)
            {
                viewModel.TutorialHubViewModel.TutorialErrorMessage = $"Could not select the tutorial file: {ex.Message}";
            }
        }

        private async void OnImportExercisesClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not ExercisesPageViewModel viewModel)
                return;

            try
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null)
                    return;

                var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Import exercises",
                    AllowMultiple = false,
                    FileTypeFilter =
                    [
                        new FilePickerFileType("Exercise JSON or CSV") { Patterns = ["*.json", "*.csv"] }
                    ]
                });
                if (files.Count == 0)
                    return;

                var path = files[0].TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    viewModel.ErrorMessage = "The selected file is not available as a local file.";
                    return;
                }

                await viewModel.ImportExercisesAsync(path);
            }
            catch (Exception ex)
            {
                viewModel.ErrorMessage = $"Could not select the exercise file: {ex.Message}";
            }
        }

        private async void OnDownloadExerciseTemplateClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not ExercisesPageViewModel viewModel)
                return;

            try
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null)
                    return;

                var destination = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save exercise import template",
                    SuggestedFileName = "kryvnoq-exercise-import-template.json",
                    FileTypeChoices =
                    [
                        new FilePickerFileType("JSON file") { Patterns = ["*.json"] }
                    ]
                });
                if (destination is null)
                    return;

                var bytes = await viewModel.DownloadExerciseImportTemplateAsync();
                await using var stream = await destination.OpenWriteAsync();
                await stream.WriteAsync(bytes);
                viewModel.ProgressMessage = "Exercise template saved.";
            }
            catch (Exception ex)
            {
                viewModel.ErrorMessage = $"Could not save the exercise template: {ex.Message}";
            }
        }

        private async void OnDownloadTutorialTemplateClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not ExercisesPageViewModel viewModel)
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
                    FileTypeChoices = [new FilePickerFileType("JSON file") { Patterns = ["*.json"] }]
                });
                if (destination is null)
                    return;

                var bytes = await viewModel.TutorialHubViewModel.DownloadTutorialImportTemplateAsync();
                await using var stream = await destination.OpenWriteAsync();
                await stream.WriteAsync(bytes);
                viewModel.TutorialHubViewModel.TutorialStatusMessage = "Tutorial template saved.";
            }
            catch (Exception ex)
            {
                viewModel.TutorialHubViewModel.TutorialErrorMessage = $"Could not save the tutorial template: {ex.Message}";
            }
        }

    }
}