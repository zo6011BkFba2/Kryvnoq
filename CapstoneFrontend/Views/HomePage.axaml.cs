using System;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CapstoneFrontend.ViewModels;

namespace CapstoneFrontend.Views
{
    public partial class HomePage : UserControl
    {
        private HomePageViewModel? _chatViewModel;
        private bool _chatScrollQueued;
        private ScrollViewer _homeScrollViewer = null!;

        public HomePage()
        {
            InitializeComponent();
            _homeScrollViewer = this.FindControl<ScrollViewer>("HomeScrollViewer")!;
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_chatViewModel is not null)
                _chatViewModel.ChatMessages.CollectionChanged -= OnChatMessagesChanged;

            _chatViewModel = DataContext as HomePageViewModel;
            if (_chatViewModel is not null)
            {
                _chatViewModel.ChatMessages.CollectionChanged += OnChatMessagesChanged;
                if (_chatViewModel.ChatMessages.Count > 0)
                    ScrollToChatEnd();
            }
        }

        private void OnChatMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScrollToChatEnd();

        private void ScrollToChatEnd()
        {
            if (_chatScrollQueued)
                return;

            _chatScrollQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _chatScrollQueued = false;
                _homeScrollViewer.ScrollToEnd();
            }, DispatcherPriority.Background);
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