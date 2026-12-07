using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using MyMoney.App.Dialogs;
using MyMoney.App.Importing;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.Importers;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>File > Import of CSV files: the account, the column-mapping dialog, remembered mappings and duplicates.</summary>
public class CsvImportTests
{
    private SampleFile file = null!;
    private string folder = null!;

    /// <summary>The sample file, with Checking's account number set to 1234.</summary>
    [SetUp]
    public void CreateFile()
    {
        this.file = new SampleFile(m => m.Accounts.FindAccount("Checking").AccountId = "1234");
        this.folder = Path.GetDirectoryName(this.file.Path)!;
    }

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private string WriteCsv(string name, string text)
    {
        string path = Path.Combine(this.folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>Two rows of a bank's export: Coffee Shop -42.10 on 2026-11-25 (ref A1), Refund 15.00 on 2026-11-28 (ref A2).</summary>
    private string BankCsv(string name = "bank.csv") => this.WriteCsv(name,
        "Posted,Description,Amount,Ref\n2026-11-25,Coffee Shop,-42.10,A1\n2026-11-28,Refund,15.00,A2\n");

    private static FileImport Import(MainWindowDriver app, string path, string? account = "Checking")
    {
        Task<FileImport?> task = app.Window.ImportFilesAsync([path], (m, _, _) => Task.FromResult(account == null ? null : m.Accounts.FindAccount(account)));
        MainWindowDriver.WaitUntil(() => task.IsCompleted);
        return task.Result!;
    }

    /// <summary>Answers the mapping dialog: Posted is the date, Description the payee, Amount the amount, Ref the FITID.</summary>
    private static void AnswerMapping(List<string>? headers = null, bool negate = false)
    {
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            CsvMapDialog map = (CsvMapDialog)dialog;
            headers?.AddRange(map.Headers);
            map.SetField("Posted", "Date");
            map.SetField("Description", "Payee");
            map.SetField("Amount", "Amount");
            map.SetField("Ref", "FITID");
            map.FindControl<CheckBox>("NegateBox")!.IsChecked = negate;
        });
        // Memo is left unmapped, which needs a confirmation (as in WPF)
        MainWindowDriver.AnswerNextDialog("Yes");
    }

    private static List<Transaction> Imported(MoneyData money, string account) =>
        money.Transactions.GetTransactionsFrom(money.Accounts.FindAccount(account)).Where(t => !string.IsNullOrEmpty(t.FITID)).OrderBy(t => t.Date).ToList();

    [AvaloniaTest]
    public void FirstImportAsksForTheMappingWhichIsKeptForNextTime()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<string> headers = [];
        AnswerMapping(headers);
        FileImport import = Import(app, this.BankCsv());

        Assert.That(headers, Is.EqualTo(new[] { "Posted", "Description", "Amount", "Ref" }));
        Assert.That(Imported(app.Money, "Checking").Select(t => (t.PayeeName, t.Amount, t.Date.ToString("yyyy-MM-dd"), t.FITID, t.Unaccepted, t.Status)),
            Is.EqualTo(new[]
            {
                ("Coffee Shop", -42.10m, "2026-11-25", "A1", true, TransactionStatus.Electronic),
                ("Refund", 15.00m, "2026-11-28", "A2", true, TransactionStatus.Electronic),
            }));
        Assert.That(import.TransactionCount, Is.EqualTo(2));
        Assert.That(import.Results.Single().Account?.Name, Is.EqualTo("Checking"));
        Assert.That(app.Get<DownloadView>("DownloadPane").IsVisible, Is.True);
        Account checking = app.Money.Accounts.FindAccount("Checking");
        string mapFile = Path.Combine(this.folder, "CsvMaps", checking.Id + ".xml");
        Assert.That(File.Exists(mapFile), Is.True, "the mapping is kept where WPF keeps it");
        Assert.That(CsvMap.Load(mapFile).Fields.Select(f => f.Field), Is.EqualTo(new[] { "Date", "Payee", "Amount", "FITID" }));

        // next time: no dialog (one would fail the wait below with a dialog left open), and no duplicates
        FileImport again = Import(app, this.BankCsv("bank2.csv"));
        Assert.That(Modal.OpenDialogs, Is.Empty);
        Assert.That(Imported(app.Money, "Checking"), Has.Count.EqualTo(2));
        Assert.That(again.TransactionCount, Is.EqualTo(2), "as in WPF, the count is of rows read, not transactions added");

        app.Click("SaveButton");
        Assert.That(Imported(this.file.Reload(), "Checking"), Has.Count.EqualTo(2));
    }

    [AvaloniaTest]
    public void NegateTurnsChargesNegative()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        AnswerMapping(negate: true);
        Import(app, this.BankCsv(), "Credit Card");
        Assert.That(Imported(app.Money, "Credit Card").Select(t => t.Amount), Is.EqualTo(new[] { 42.10m, -15.00m }));
    }

    [AvaloniaTest]
    public void CancellingTheMappingImportsNothing()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        int before = app.Money.Transactions.Count;
        MainWindowDriver.AnswerNextDialog("Cancel");
        FileImport import = Import(app, this.BankCsv());
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
        Assert.That(import.TransactionCount, Is.EqualTo(0));
        Assert.That(Modal.OpenDialogs, Is.Empty, "no error message");
    }

    [AvaloniaTest]
    public void CancellingTheAccountImportsNothing()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        int before = app.Money.Transactions.Count;
        FileImport import = Import(app, this.BankCsv(), account: null);
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
        Assert.That(import.Results, Is.Empty);
        Assert.That(Modal.OpenDialogs, Is.Empty, "no error message (WPF goes on with no account and fails)");
    }

    [AvaloniaTest]
    public void AFieldMappedTwiceIsRefused()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string? error = null;
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            CsvMapDialog map = (CsvMapDialog)dialog;
            map.SetField("Posted", "Date");
            map.SetField("Ref", "Date");
        });
        MainWindowDriver.AnswerNextDialog("Cancel", beforeAnswer: dialog => error = dialog.FindControl<TextBlock>("CsvMapErrorText")!.Text);
        Import(app, this.BankCsv());
        Assert.That(error, Is.EqualTo("You have mapped the field 'Date' twice."));
    }

    [AvaloniaTest]
    public void AnAccountNumberColumnSplitsTheFileByAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string csv = this.WriteCsv("all.csv",
            "Account Number,Account,Posted,Description,Amount,Ref\n" +
            "1234,My Checking,2026-11-25,Coffee Shop,-42.10,A1\n" +
            "9999,My Card,2026-11-26,Bookstore,-9.99,B1\n" +
            "1234,My Checking,2026-11-28,Refund,15.00,A2\n");
        // the unknown account 9999 asks for its account; then the mapping is asked once, for the first account
        string? title = null;
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: dialog =>
        {
            title = dialog.Title;
            ListBox list = dialog.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "AccountChoices");
            list.SelectedItem = list.Items.OfType<Account>().Single(a => a.Name == "Credit Card");
        });
        AnswerMapping();
        Task<FileImport?> task = app.Window.ImportFilesAsync([csv]);
        MainWindowDriver.WaitUntil(() => task.IsCompleted);

        Assert.That(title, Is.EqualTo("Select Account for: 9999"));
        Assert.That(Imported(app.Money, "Checking").Select(t => t.PayeeName), Is.EqualTo(new[] { "Coffee Shop", "Refund" }));
        Assert.That(Imported(app.Money, "Credit Card").Select(t => (t.PayeeName, t.Amount)), Is.EqualTo(new[] { ("Bookstore", -9.99m) }));
        Assert.That(task.Result!.Results.Select(r => r.Account?.Name), Is.EquivalentTo(new[] { "Checking", "Credit Card" }));
        Assert.That(Modal.OpenDialogs, Is.Empty);
    }

    private static MenuItem AccountItem(MainWindowDriver app, string header) =>
        app.Accounts.ContextMenu!.Items.OfType<MenuItem>().Single(i => (string?)i.Header == header);

    [AvaloniaTest]
    public void ImportCsvIntoTheSelectedAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Credit Card");
        Assert.That(AccountItem(app, "Edit CSV _Mapping…").IsEnabled, Is.False, "no mapping yet");
        Assert.That(Directory.Exists(Path.Combine(this.folder, "CsvMaps")), Is.False, "checking for one creates nothing");

        AnswerMapping();
        Task<FileImport?> task = app.Window.ImportCsvIntoAsync(app.Money.Accounts.FindAccount("Credit Card"), this.BankCsv());
        MainWindowDriver.WaitUntil(() => task.IsCompleted);

        Assert.That(Imported(app.Money, "Credit Card").Select(t => t.PayeeName), Is.EqualTo(new[] { "Coffee Shop", "Refund" }));
        Assert.That(task.Result!.Results.Single().Message, Is.EqualTo("Downloaded 2 transactions"));
        Assert.That(app.Get<DownloadView>("DownloadPane").IsVisible, Is.True);
        app.SelectAccount("Credit Card"); // the results pane cleared the sidebar selection
        Assert.That(AccountItem(app, "Edit CSV _Mapping…").IsEnabled, Is.True, "now it has one");
    }

    [AvaloniaTest]
    public void ImportCsvIntoAnAccountRefusesAFileWithAnAccountColumn()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        int before = app.Money.Transactions.Count;
        string csv = this.WriteCsv("all.csv", "Account,Posted,Description,Amount\nMine,2026-11-25,Coffee Shop,-42.10\n");
        Task<FileImport?> task = app.Window.ImportCsvIntoAsync(app.Money.Accounts.FindAccount("Checking"), csv);
        MainWindowDriver.WaitUntil(() => task.IsCompleted);
        Assert.That(task.Result!.Results.Single().Message, Does.Contain("Please use File/Import instead"));
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
    }

    [AvaloniaTest]
    public void EditCsvMappingChangesTheSavedMapping()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        AnswerMapping();
        Import(app, this.BankCsv());
        app.SelectAccount("Checking");

        List<string> headers = [];
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            CsvMapDialog map = (CsvMapDialog)dialog;
            headers.AddRange(map.Headers);
            map.SetField("Ref", null);
            map.FindControl<CheckBox>("NegateBox")!.IsChecked = true;
        });
        MainWindowDriver.AnswerNextDialog("Yes"); // fields left unmapped
        AccountItem(app, "Edit CSV _Mapping…").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();

        Assert.That(headers, Is.EqualTo(new[] { "Posted", "Description", "Amount", "Ref" }));
        CsvMap saved = CsvMap.Load(Path.Combine(this.folder, "CsvMaps", app.Money.Accounts.FindAccount("Checking").Id + ".xml"));
        Assert.That((saved.Negate, saved.Fields[3].Field), Is.EqualTo((true, (string?)null)));
        Assert.That(app.Status, Is.EqualTo("Saved the CSV mapping of Checking"));

        // cancelling leaves it as it was
        MainWindowDriver.AnswerNextDialog("Cancel");
        AccountItem(app, "Edit CSV _Mapping…").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
        Assert.That(CsvMap.Load(Path.Combine(this.folder, "CsvMaps", app.Money.Accounts.FindAccount("Checking").Id + ".xml")).Negate, Is.True);
    }
}
