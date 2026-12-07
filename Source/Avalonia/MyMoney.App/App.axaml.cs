using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Walkabout.Utilities;

namespace MyMoney.App;

/// <summary>The Avalonia application: wires the core's UI hooks and opens the main window.</summary>
public partial class App : Application
{
    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        // the core marshals change notifications to the UI thread through this
        UiDispatcher.Context = SynchronizationContext.Current;
        // the core's questions and error messages
        MessageBoxEx.Handler = MessageDialog.Show;
        // the CSV importer's column-mapping dialog
        Walkabout.Dialogs.CsvImportDialog.Handler = Dialogs.CsvMapDialog.Show;
        // the core's log (the OFX code needs one), in the same folder as the WPF app's
        if (Log.Instance == null)
        {
            string logs = Path.Combine(Path.GetTempPath(), "MyMoney", "Logs");
            Directory.CreateDirectory(logs);
            _ = new Log(logs);
        }

        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string? fileToOpen = desktop.Args is { Length: > 0 } args ? args[0] : null;
            desktop.MainWindow = new MainWindow(fileToOpen);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
