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
        // the save picker of exports
        Microsoft.Win32.SaveFileDialog.Handler = Dialogs.SaveFilePicker.Ask;
        // the core's log (the OFX code needs one), in the same folder as the WPF app's
        if (Log.Instance == null)
        {
            string logs = Path.Combine(Path.GetTempPath(), "MyMoney", "Logs");
            Directory.CreateDirectory(logs);
            _ = new Log(logs);
        }

        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // the app's settings (recent files, last file): the desktop app only, so tests never touch them
            AppSettings.Load();
            Themes.Apply(AppSettings.Current?.Theme);
            // the windows' icon (App.axaml) is ignored by macOS, whose Dock needs it set on the application
            MacDockIcon.Apply();
            // a file on the command line, else the one open last time, as in WPF
            string? last = AppSettings.Current?.Database;
            string? fileToOpen = desktop.Args is { Length: > 0 } args ? args[0] : File.Exists(last) ? last : null;
            desktop.MainWindow = new MainWindow(fileToOpen);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
