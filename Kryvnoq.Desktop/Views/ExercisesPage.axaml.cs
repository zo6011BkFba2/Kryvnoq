using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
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

        private async void OnExportExercisesJsonClick(object? sender, RoutedEventArgs e) =>
            await ExportExercisesAsync("json");

        private async void OnExportExercisesCsvClick(object? sender, RoutedEventArgs e) =>
            await ExportExercisesAsync("csv");

        private async Task ExportExercisesAsync(string format)
        {
            if (DataContext is not ExercisesPageViewModel viewModel)
                return;

            try
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null)
                    return;

                var extension = format == "csv" ? "csv" : "json";
                var destination = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Export exercise catalog",
                    SuggestedFileName = $"kryvnoq-exercises.{extension}",
                    FileTypeChoices = [new FilePickerFileType($"{extension.ToUpperInvariant()} file") { Patterns = [$"*.{extension}"] }]
                });
                if (destination is null)
                    return;

                var content = await viewModel.ExportExercisesAsync(format);
                await using var stream = await destination.OpenWriteAsync();
                await stream.WriteAsync(content);
                viewModel.ProgressMessage = "Exercise catalog exported.";
            }
            catch (Exception ex)
            {
                viewModel.ErrorMessage = $"Could not export exercises: {ex.Message}";
            }
        }

        private async void OnImportModuleContentClick(object? sender, RoutedEventArgs e)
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
                    Title = "Import training module content",
                    AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("Training module JSON or CSV") { Patterns = ["*.json", "*.csv"] }]
                });
                if (files.Count == 0)
                    return;

                var path = files[0].TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    viewModel.ErrorMessage = "The selected file is not available as a local file.";
                    return;
                }

                await viewModel.ImportTrainingModuleContentAsync(path);
            }
            catch (Exception ex)
            {
                viewModel.ErrorMessage = $"Could not select module content: {ex.Message}";
            }
        }

        private async void OnDownloadModuleTemplatesClick(object? sender, RoutedEventArgs e)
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
                    Title = "Save training module templates",
                    SuggestedFileName = "kryvnoq-module-templates.zip",
                    FileTypeChoices = [new FilePickerFileType("ZIP archive") { Patterns = ["*.zip"] }]
                });
                if (destination is null)
                    return;

                var tutorialTemplate = await viewModel.TutorialCatalog.DownloadTutorialImportTemplateAsync();
                var exerciseTemplate = await viewModel.DownloadExerciseImportTemplateAsync();
                using var archiveBytes = new MemoryStream();
                using (var archive = new ZipArchive(archiveBytes, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await AddTemplateAsync(archive, "tutorial-module-template.json", tutorialTemplate);
                    await AddTemplateAsync(archive, "practice-module-template.json", exerciseTemplate);
                }

                await using var stream = await destination.OpenWriteAsync();
                await stream.WriteAsync(archiveBytes.ToArray());
                viewModel.ProgressMessage = "Module templates saved.";
            }
            catch (Exception ex)
            {
                viewModel.ErrorMessage = $"Could not save module templates: {ex.Message}";
            }
        }

        private static async Task AddTemplateAsync(ZipArchive archive, string fileName, byte[] content)
        {
            var entry = archive.CreateEntry(fileName, CompressionLevel.Optimal);
            await using var stream = entry.Open();
            await stream.WriteAsync(content);
        }

    }
}