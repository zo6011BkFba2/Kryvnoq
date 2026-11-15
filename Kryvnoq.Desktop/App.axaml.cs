using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Kryvnoq.Desktop.Services;
using Kryvnoq.Desktop.ViewModels;
using Kryvnoq.Desktop.Views;

namespace Kryvnoq.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(ApiClient.CreateDefault()),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}