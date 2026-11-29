using System.ComponentModel;
using System.Windows;
using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.App.ViewModels;

namespace BambuTimelapseManager.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel viewModel;
    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        Height = Math.Min(1020, SystemParameters.WorkArea.Height - 32);
        MaxHeight = SystemParameters.WorkArea.Height;
        this.viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Saved += () => DialogResult = true;
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this, viewModel.Theme);
        Loaded += (_, _) =>
        {
            if (viewModel.LoadCommand.CanExecute(null)) viewModel.LoadCommand.Execute(null);
        };
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        // The save callback has finished before Saved is raised.
        if (viewModel.IsSaving && DialogResult != true) e.Cancel = true;
        base.OnClosing(e);
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) { if (!viewModel.IsSaving) DialogResult = false; }
    private void AccessCode_Changed(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel model) model.NewAccessCode = AccessCodeInput.Password;
    }
    protected override void OnClosed(EventArgs e)
    {
        viewModel.NewAccessCode = "";
        AccessCodeInput.Clear();
        base.OnClosed(e);
    }
}
