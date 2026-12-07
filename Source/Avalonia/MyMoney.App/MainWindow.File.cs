using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>The File menu beyond Open and Save, ported from WPF: New, Save As, Open Containing Folder and Recent Files.</summary>
public partial class MainWindow
{
    private const int MaxRecentFiles = 10;

    /// <summary>Recently opened files, oldest first (WPF's order in the settings file).</summary>
    private readonly List<string> recentFiles = [];

    /// <summary>Asks where to save, through the core's save dialog (tests answer it); null when cancelled.</summary>
    private static string? AskSaveFile(string title, string suggested, string filter)
    {
        Microsoft.Win32.SaveFileDialog picker = new Microsoft.Win32.SaveFileDialog { Title = title, FileName = suggested, Filter = filter };
        return picker.ShowDialog() == true ? picker.FileName : null;
    }

    /// <summary>File > New: creates an empty database and opens it (after saving or discarding changes, as WPF asks).</summary>
    private async void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (!await this.ConfirmDiscardOrSaveAsync())
        {
            return;
        }
        if (this.money != null && await MessageDialog.ShowAsync(new MessageRequest("Are you sure you want to create a new money database?",
                "New Database", null, MessageBoxButton.OKCancel, MessageBoxImage.Warning)) != MessageBoxResult.OK)
        {
            return;
        }
        string? path = AskSaveFile("New money database", "MyMoney.mmdb", "MyMoney database (*.mmdb)|*.mmdb");
        if (path == null)
        {
            return;
        }
        if (File.Exists(path))
        {
            await MessageDialog.ShowAsync(new MessageRequest("Sorry that file already exists, please try a new name.", "Create Error", null,
                MessageBoxButton.OK, MessageBoxImage.Error));
            return;
        }
        try
        {
            SqliteDatabase database = new SqliteDatabase { DatabasePath = path };
            database.Create();
            database.LazyCreateTables();
            new MoneyData().Save(database);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Create Error", ex.ToString(), MessageBoxButton.OK, MessageBoxImage.Error));
            return;
        }
        this.dirty = false; // the old file's changes were saved or discarded above
        await this.OpenFileAsync(path);
    }

    /// <summary>
    /// File > Save As: a new MyMoney database (which then becomes the open file, as in WPF), or a copy as XML, binary
    /// XML, or CSV of the transactions shown. Unlike WPF, no password is offered: the core keeps passwords in the
    /// Windows credential store, and its SQLite build has no encryption.
    /// </summary>
    private async void OnSaveAsClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.database == null)
        {
            return;
        }
        this.CommitAll();
        string? path = AskSaveFile("Save as", Path.GetFileName(this.database.DatabasePath),
            "MyMoney database (*.mmdb)|*.mmdb|XML files (*.xml)|*.xml|Binary XML files (*.bxml)|*.bxml|CSV files (*.csv)|*.csv");
        if (path == null)
        {
            return;
        }
        if (File.Exists(path))
        {
            await MessageDialog.ShowAsync(new MessageRequest("Sorry that file already exists, please try a new name.", "Save As Error", null,
                MessageBoxButton.OK, MessageBoxImage.Error));
            return;
        }
        string extension = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            switch (extension)
            {
                case ".mmdb":
                case ".db":
                    SqliteDatabase database = new SqliteDatabase { DatabasePath = path };
                    database.Create();
                    database.LazyCreateTables();
                    this.money.MarkAllNew(); // every row is written to the new file
                    this.money.Save(database);
                    this.dirty = false;
                    await this.OpenFileAsync(path); // the new file is the one open now
                    break;
                case ".xml":
                    new XmlStore(path, null).Save(this.money);
                    this.ShowMessage($"Saved a copy to {path}");
                    break;
                case ".bxml":
                    new BinaryXmlStore(path, null).Save(this.money);
                    this.ShowMessage($"Saved a copy to {path}");
                    break;
                case ".csv":
                    new CsvStore(path, this.Transactions.IsVisible ? this.Transactions.ShownRows : []).Save(this.money);
                    this.ShowMessage($"Saved the transactions shown to {path}");
                    break;
                default:
                    await MessageDialog.ShowAsync(new MessageRequest($"Don't know how to write file of type '{extension}'", "Save As Error", null,
                        MessageBoxButton.OK, MessageBoxImage.Error));
                    break;
            }
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Error Saving", ex.ToString(), MessageBoxButton.OK, MessageBoxImage.Error));
        }
    }

    /// <summary>Opens the folder holding the database in the file manager.</summary>
    private void OnOpenContainingFolderClick(object? sender, RoutedEventArgs e)
    {
        string? folder = this.database == null ? null : Path.GetDirectoryName(this.database.DatabasePath);
        if (folder != null && Directory.Exists(folder))
        {
            InternetExplorer.OpenUrl(IntPtr.Zero, folder);
        }
    }

    // ---------------------------------------------------------------- recent files

    /// <summary>Fills Recent Files from the settings (files that no longer exist are dropped, as in WPF).</summary>
    private void LoadRecentFiles()
    {
        this.recentFiles.Clear();
        foreach (string file in AppSettings.Current?.RecentFiles ?? [])
        {
            this.AddRecentFileName(file);
        }
        this.SyncRecentFilesMenu();
    }

    /// <summary>Puts <paramref name="path"/> at the top of Recent Files and remembers it as the file to open next time.</summary>
    private void RememberOpenedFile(string path)
    {
        this.AddRecentFileName(path);
        this.SyncRecentFilesMenu();
        if (AppSettings.Current is { } settings)
        {
            settings.RecentFiles = this.recentFiles.ToArray();
            settings.Database = path;
            AppSettings.Save();
        }
    }

    private void AddRecentFileName(string path)
    {
        this.recentFiles.Remove(path);
        if (!File.Exists(path))
        {
            return;
        }
        this.recentFiles.Add(path);
        if (this.recentFiles.Count > MaxRecentFiles)
        {
            this.recentFiles.RemoveAt(0);
        }
    }

    /// <summary>The newest file first, numbered as in WPF.</summary>
    private void SyncRecentFilesMenu()
    {
        this.MenuRecentFiles.Items.Clear();
        int number = 1;
        foreach (string file in Enumerable.Reverse(this.recentFiles))
        {
            MenuItem item = new MenuItem { Header = $"_{number++} {file}", Tag = file };
            item.Click += this.OnRecentFileClick;
            this.MenuRecentFiles.Items.Add(item);
        }
        this.MenuRecentFiles.IsEnabled = this.recentFiles.Count > 0;
    }

    private async void OnRecentFileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string path } && await this.ConfirmDiscardOrSaveAsync())
        {
            await this.OpenFileAsync(path);
        }
    }

    /// <summary>The recent files, newest first.</summary>
    internal IReadOnlyList<string> RecentFiles => Enumerable.Reverse(this.recentFiles).ToList();
}
