using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Kryvnoq.Desktop;
using Kryvnoq.Desktop.Services;
using Kryvnoq.Desktop.Views;
using Kryvnoq.Desktop.ViewModels;
using Kryvnoq.Tests.Infrastructure;
using Avalonia.VisualTree;
using System.Threading;

namespace Kryvnoq.Tests;

public sealed class HomePageLayoutTests
{
    [Fact]
    public async Task DashboardReclaimsFindingDrawerSpaceAfterItCloses()
    {
        using var userData = new TemporaryUserData();
        using var session = HeadlessUnitTestSession.StartNew(typeof(App));
        await session.Dispatch(() =>
        {
            const string emptyDashboard = """
                {"vulnerabilities":[],"counts":{"severe":0,"high":0,"medium":0,"low":0,"info":0,"unknown":0,"total":0},"page":1,"pageSize":50,"filteredCount":0}
                """;
            var handler = new FakeApiHandler((_, _, _) => Task.FromResult(FakeApiHandler.JsonResponse(emptyDashboard)));
            var api = new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") });
            var settings = new SettingsPageViewModel(api, userData.Root);
            var page = new HomePage();
            var dashboard = page.FindControl<ScrollViewer>("DashboardContent")!;
            var viewModel = new HomePageViewModel(api, settings, localDataDirectory: userData.Root)
            {
                IsChatExpanded = false,
                IsInspectorOpen = true,
                IsGlobalNotesOpen = false
            };
            page.DataContext = viewModel;
            var availableSize = new Size(1280, 800);
            var bounds = new Rect(0, 0, availableSize.Width, availableSize.Height);
            var window = new Window { Content = page, Width = availableSize.Width, Height = availableSize.Height };
            window.Show();

            window.Measure(availableSize);
            window.Arrange(bounds);
            var widthWithDrawer = dashboard.Bounds.Width;

            viewModel.IsInspectorOpen = false;
            window.GetLayoutManager()!.ExecuteLayoutPass();
            var widthAfterClose = dashboard.Bounds.Width;

            Assert.True(
                widthAfterClose >= widthWithDrawer + 300,
                $"Expected the dashboard to regain approximately 360 px after closing the drawer. " +
                $"It measured {widthWithDrawer:0} px open and {widthAfterClose:0} px closed " +
                $"(window {window.Bounds}, page {page.Bounds}, dashboard visible={dashboard.IsVisible}).");
            window.Close();
        }, CancellationToken.None);
    }
}
