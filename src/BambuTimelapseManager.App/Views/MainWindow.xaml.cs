using System.Collections.Specialized;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.App.ViewModels;
using Forms = System.Windows.Forms;

namespace BambuTimelapseManager.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private Forms.NotifyIcon? tray;
    private bool closing;
    private bool scrollPending;
    private bool settingsOpen;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        DataContext = viewModel;
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this, viewModel.Settings.Theme);
        viewModel.SettingsRequested += ShowSettings;
        viewModel.CopyRequested += text =>
        {
            try { Clipboard.SetText(text.Length == 0 ? " " : text); }
            catch (Exception error) { viewModel.ReportError(error); }
        };
        viewModel.ExportRequested += ExportLogs;
        viewModel.Logs.CollectionChanged += Logs_CollectionChanged;
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.AutoScroll)) QueueScroll(); };
        InitializeTray();
    }

    private void InitializeTray()
    {
        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        using var source = new System.Drawing.Icon(stream);
        tray = new Forms.NotifyIcon { Icon = (System.Drawing.Icon)source.Clone(), Text = "Bambu Timelapse Manager", Visible = false };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Ouvrir", null, (_, _) => Dispatcher.Invoke(Restore));
        menu.Items.Add("Quitter", null, (_, _) => Dispatcher.Invoke(Close));
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(Restore);
    }
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && viewModel.Settings.MinimizeToTray)
        {
            if (tray is not null) tray.Visible = true;
            Hide();
        }
    }
    public void Restore()
    {
        Show(); WindowState = WindowState.Normal; Activate();
        if (tray is not null) tray.Visible = false;
    }
    private void ShowSettings()
    {
        if (settingsOpen) return;
        settingsOpen = true;
        try
        {
            var settings = new SettingsViewModel(viewModel.Settings, viewModel.ReadConfigurationAsync, viewModel.ApplySettingsAsync);
            new SettingsWindow(settings) { Owner = this }.ShowDialog();
        }
        finally { settingsOpen = false; }
    }
    private async void ExportLogs(string text)
    {
        var dialog = new SaveFileDialog { Title = "Exporter les logs affichés", Filter = "Fichier texte (*.txt)|*.txt", DefaultExt = ".txt",
            FileName = "bambu-logs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" };
        if (dialog.ShowDialog(this) != true) return;
        try { await File.WriteAllTextAsync(dialog.FileName, text, new UTF8Encoding(false)); }
        catch (Exception error) { viewModel.ReportError(error); }
    }
    private void Logs_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueScroll();
    private void QueueScroll()
    {
        if (!viewModel.AutoScroll || scrollPending) return;
        scrollPending = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            scrollPending = false;
            if (viewModel.AutoScroll && LogList.Items.Count > 0) LogList.ScrollIntoView(LogList.Items[LogList.Items.Count - 1]);
        });
    }
    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closing) return;
        e.Cancel = true;
        closing = true;
        IsEnabled = false;
        if (tray is not null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            var icon = tray.Icon;
            tray.Dispose(); icon?.Dispose(); tray = null;
        }
        try { await viewModel.StopAsync(); }
        finally { System.Windows.Application.Current.Shutdown(); }
    }
}
