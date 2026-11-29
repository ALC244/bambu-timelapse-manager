using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BambuTimelapseManager.App.ViewModels;
using BambuTimelapseManager.App.Views;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.App.Infrastructure;

/// <summary>Render the real WPF views with fixed demo settings, without capturing the user's desktop.</summary>
public sealed class DocumentationCapture : IDisposable
{
    private readonly StringWriter errors = new(CultureInfo.InvariantCulture);
    private readonly TextWriterTraceListener listener;
    private readonly SourceLevels previousLevel;

    public DocumentationCapture()
    {
        listener = new(errors);
        previousLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
    }

    public async Task SaveAsync(MainWindow window, MainViewModel model, string directory)
    {
        if (!model.IsDemo) throw new InvalidOperationException("Documentation capture requires demo mode.");
        Directory.CreateDirectory(directory);
        await IdleAsync(window);

        // Exercise renamed filter values against the simulated log stream.
        model.SearchText = "threshold";
        if (model.LogsView.Cast<LogEntry>().Count() != 1) throw new InvalidOperationException("Log search regression.");
        model.SearchText = "";
        model.ServiceFilter = "Cleanup";
        if (model.LogsView.Cast<LogEntry>().Count() != 2) throw new InvalidOperationException("Service filter regression.");
        model.ServiceFilter = "All services";
        await IdleAsync(window);
        SaveContent(window, Path.Combine(directory, "dashboard.png"));

        var settingsModel = new SettingsViewModel(model.Settings, model.ReadConfigurationAsync, (_, _) => Task.CompletedTask);
        var settingsWindow = new SettingsWindow(settingsModel) { Owner = window, Height = 960 };
        settingsWindow.Show();
        settingsModel.LoadCommand.Execute(null);
        await IdleAsync(settingsWindow);
        if (settingsModel.IsSaving || settingsModel.Error.Length > 0 || settingsModel.PrinterHost != "printer.local")
            throw new InvalidOperationException("Demo configuration did not load correctly.");
        SaveContent(settingsWindow, Path.Combine(directory, "settings.png"));
        settingsWindow.Close();

        ThemeService.Apply("Light");
        await IdleAsync(window);
        SaveContent(window, Path.Combine(directory, "dashboard-light.png"));
        ThemeService.Apply("Dark");

        var confirmation = new ConfirmationWindow("Apply the printer address, access code and folder to both Docker services?\n\nServices may be recreated and a download interrupted. Existing videos will stay in their current folder. Cleanup will remain in dry-run mode.\n\nA private configuration backup will be kept in WSL.") { Owner = window };
        confirmation.Show();
        await IdleAsync(confirmation);
        confirmation.Close();

        listener.Flush();
        if (errors.GetStringBuilder().Length > 0)
            throw new InvalidOperationException("WPF binding validation failed: " + errors);
    }

    private static Task IdleAsync(Window window) => window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).Task;

    private static void SaveContent(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var width = (int)Math.Ceiling(content.ActualWidth + 48);
        var height = (int)Math.Ceiling(content.ActualHeight + 48);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
            context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.Fill }, null,
                new Rect(24, 24, content.ActualWidth, content.ActualHeight));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    public void Dispose()
    {
        PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = previousLevel;
        listener.Dispose();
        errors.Dispose();
    }
}
