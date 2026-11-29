using System.Windows;
using BambuTimelapseManager.App.Infrastructure;

namespace BambuTimelapseManager.App.Views;

public partial class ConfirmationWindow : Window
{
    public ConfirmationWindow(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this,
            System.Windows.Application.Current.MainWindow?.DataContext is ViewModels.MainViewModel model ? model.Settings.Theme : "Dark");
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Continue_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
