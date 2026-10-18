using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CapstoneFrontend.ViewModels;

namespace CapstoneFrontend.Views
{
    public partial class HomePage : UserControl
    {
        public HomePage()
        {
            InitializeComponent();
            DataContext = new HomePageViewModel();
        }
    }
}