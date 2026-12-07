using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Walkabout.Data;
using Walkabout.Utilities;

namespace MyMoney.App.Tests;

/// <summary>File > New, Save As, Open Containing Folder and Recent Files.</summary>
public class FileMenuTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private string Folder => Path.GetDirectoryName(this.file.Path)!;

    /// <summary>Runs <paramref name="action"/> answering save pickers with <paramref name="path"/>, recording what opens.</summary>
    private static List<string> WithSavePicker(string path, Action action)
    {
        List<string> opened = [];
        Func<Microsoft.Win32.SaveFileDialog, string> savedPicker = Microsoft.Win32.SaveFileDialog.Handler;
        Action<string> savedOpener = InternetExplorer.Handler;
        Microsoft.Win32.SaveFileDialog.Handler = _ => path;
        InternetExplorer.Handler = opened.Add;
        try
        {
            action();
        }
        finally
        {
            Microsoft.Win32.SaveFileDialog.Handler = savedPicker;
            InternetExplorer.Handler = savedOpener;
        }
        return opened;
    }

    private static string? OpenFile(MainWindowDriver app) => app.Get<TextBlock>("FileText").Text;

    [AvaloniaTest]
    public void SaveAsDatabaseWritesEverythingAndOpensTheNewFile()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction market = app.Rows.Single(r => r.PayeeName == "Market");
        Assert.That(app.EditCell(market, "Memo", "unsaved edit"), Is.True);
        string copy = Path.Combine(this.Folder, "copy.mmdb");

        WithSavePicker(copy, () => app.ClickMenu("MenuSaveAs"));
        MainWindowDriver.WaitUntil(() => OpenFile(app) == copy);

        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));
        SqliteDatabase saved = new SqliteDatabase { DatabasePath = copy };
        Walkabout.Data.MyMoney reloaded = saved.Load(null);
        Assert.That(reloaded.Transactions.GetAllTransactions().Count(), Is.EqualTo(this.file.Reload().Transactions.GetAllTransactions().Count()));
        Assert.That(reloaded.Transactions.FindTransactionById(market.Id).Memo, Is.EqualTo("unsaved edit"));
        Assert.That(this.file.Reload().Transactions.FindTransactionById(market.Id).Memo, Is.Not.EqualTo("unsaved edit"), "the original is untouched");
        Assert.That(app.Window.FindControl<MenuItem>("MenuRecentFiles")!.Items.OfType<MenuItem>().First().Tag, Is.EqualTo(copy), "newest first");
    }

    [AvaloniaTest]
    public void SaveAsRefusesAnExistingFile()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        WithSavePicker(this.file.Path, () => app.ClickMenu("MenuSaveAs"));
        Assert.That(seen.Single(), Does.Contain("already exists"));
    }

    [AvaloniaTest]
    public void SaveAsXmlAndCsvWriteCopies()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string xml = Path.Combine(this.Folder, "copy.xml");
        WithSavePicker(xml, () => app.ClickMenu("MenuSaveAs"));
        Walkabout.Data.MyMoney fromXml = new XmlStore(xml, null).Load(null);
        Assert.That(fromXml.Transactions.GetAllTransactions().Count(), Is.EqualTo(app.Money.Transactions.GetAllTransactions().Count()));
        Assert.That(OpenFile(app), Is.EqualTo(this.file.Path), "a copy: the database stays open");

        app.SelectAccount("Checking");
        string csv = Path.Combine(this.Folder, "checking.csv");
        WithSavePicker(csv, () => app.ClickMenu("MenuSaveAs"));
        Assert.That(File.ReadAllLines(csv).Count(l => l.Length > 0), Is.EqualTo(app.Rows.Count + 1), "a header and the rows shown");
    }

    [AvaloniaTest]
    public void NewCreatesAnEmptyDatabaseAndRecentFilesReopens()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string fresh = Path.Combine(this.Folder, "fresh.mmdb");
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        WithSavePicker(fresh, () => app.ClickMenu("MenuNew"));
        MainWindowDriver.WaitUntil(() => OpenFile(app) == fresh);

        Assert.That(seen.Single(), Does.Contain("create a new money database"));
        Assert.That(app.Money.Accounts.Count, Is.EqualTo(0));
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(0));

        MenuItem[] recent = app.Window.FindControl<MenuItem>("MenuRecentFiles")!.Items.OfType<MenuItem>().ToArray();
        Assert.That(recent.Select(i => i.Tag), Is.EqualTo(new[] { fresh, this.file.Path }));
        Assert.That(recent.Select(i => i.Header), Is.EqualTo(new[] { "_1 " + fresh, "_2 " + this.file.Path }));
        recent[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.WaitUntil(() => OpenFile(app) == this.file.Path);
        Assert.That(app.Money.Accounts.FindAccount("Checking"), Is.Not.Null);
    }

    [AvaloniaTest]
    public void OpenContainingFolderOpensTheDatabaseFolder()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<string> opened = WithSavePicker("unused", () => app.ClickMenu("MenuOpenContainingFolder"));
        Assert.That(opened, Is.EqualTo(new[] { this.Folder }));
    }

    [AvaloniaTest]
    public void HelpMenuShowsAboutAndOpensHelpAndLogs()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        app.ClickMenu("MenuHelpAbout");
        Assert.That(seen.Single(), Does.StartWith("MyMoney, Version "));

        List<string> opened = WithSavePicker("unused", () =>
        {
            app.ClickMenu("MenuViewHelp");
            app.ClickMenu("MenuViewLogs");
        });
        Assert.That(opened, Is.EqualTo(new[] { MainWindow.HelpUrl, Log.Instance.LogPath }));
    }
}
