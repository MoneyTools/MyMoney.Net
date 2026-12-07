using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Dialogs;
using MyMoney.App.Importing;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>
/// Merging another .mmdb file (File > Import), and the attachment and statement folders WPF keeps next to the
/// database following the data while a file is open.
/// </summary>
public class MergeAndAttachmentTests
{
    private SampleFile file = null!;
    private string folder = null!;

    [SetUp]
    public void CreateFile()
    {
        this.file = new SampleFile();
        this.folder = Path.GetDirectoryName(this.file.Path)!;
    }

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private string Attachments => Path.Combine(this.folder, "sample.Attachments");

    private static Transaction Find(MoneyData m, string account, string payee) =>
        m.Transactions.GetTransactionsFrom(m.Accounts.FindAccount(account)).Single(t => t.PayeeName == payee);

    /// <summary>
    /// A copy of the sample file made "elsewhere": the Market groceries in Checking get a memo, and a new Bakery
    /// transaction (-7.25, with a receipt attached) is added to Checking.
    /// </summary>
    private string MakeOtherCopy()
    {
        string other = Path.Combine(this.folder, "laptop.mmdb");
        File.Copy(this.file.Path, other);
        SqliteDatabase database = new SqliteDatabase { DatabasePath = other };
        database.Create();
        MoneyData m = database.Load(null);
        Find(m, "Checking", "Market").Memo = "weekly shop";
        Account checking = m.Accounts.FindAccount("Checking");
        Transaction bakery = m.Transactions.NewTransaction(checking);
        bakery.Date = new DateTime(2026, 11, 29);
        bakery.Payee = m.Payees.FindPayee("Bakery", true);
        bakery.Amount = -7.25m;
        m.Transactions.AddTransaction(bakery);
        m.Save(database);

        string receipts = Path.Combine(this.folder, "laptop.Attachments", "Checking");
        Directory.CreateDirectory(receipts);
        File.WriteAllText(Path.Combine(receipts, bakery.Id + ".txt"), "bakery receipt");
        return other;
    }

    private static FileImport Import(MainWindowDriver app, string path)
    {
        Task<FileImport?> task = app.Window.ImportFilesAsync([path]);
        MainWindowDriver.WaitUntil(() => task.IsCompleted);
        return task.Result!;
    }

    [AvaloniaTest]
    public void MergingAnotherCopyBringsItsChangesAndAttachments()
    {
        string other = this.MakeOtherCopy();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        FileImport import = Import(app, other);

        Assert.That(seen.Single(), Does.StartWith("Merging money databases only works if both started with the same state"));
        Assert.That(Find(app.Money, "Checking", "Market").Memo, Is.EqualTo("weekly shop"));
        Transaction bakery = Find(app.Money, "Checking", "Bakery");
        Assert.That((bakery.Amount, bakery.Memo ?? ""), Is.EqualTo((-7.25m, "")), "no payee name in the memo (the core's Merge puts it there)");
        Assert.That(Find(app.Money, "Checking", "Employer").Memo ?? "", Is.EqualTo(""), "an unchanged transaction is left alone");
        Assert.That(bakery.HasAttachment, Is.True);
        string[] copied = Directory.GetFiles(Path.Combine(this.Attachments, "Checking"));
        Assert.That(copied.Select(Path.GetFileName), Is.EqualTo(new[] { bakery.Id + ".txt" }), "named after the transaction added here");
        Assert.That(File.ReadAllText(copied[0]), Is.EqualTo("bakery receipt"));

        DownloadDataSummary(import, out string? checkingMessage);
        Assert.That(checkingMessage, Is.EqualTo("Merged 2 transactions"));
        Assert.That(import.TransactionCount, Is.EqualTo(2));
        Assert.That(Modal.OpenDialogs, Is.Empty);

        app.Click("SaveButton");
        Assert.That(Find(this.file.Reload(), "Checking", "Bakery").HasAttachment, Is.True);
    }

    private static void DownloadDataSummary(FileImport import, out string? checkingMessage) =>
        checkingMessage = import.Results.Single(r => r.Account?.Name == "Checking").Message;

    [AvaloniaTest]
    public void MergingIsCancelledAtTheWarning()
    {
        string other = this.MakeOtherCopy();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        int before = app.Money.Transactions.Count;
        MainWindowDriver.AnswerNextDialog("Cancel");
        Import(app, other);
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
        Assert.That(Directory.Exists(this.Attachments), Is.False, "nothing written");
    }

    [AvaloniaTest]
    public void OpeningAFileCreatesNoFoldersNextToIt()
    {
        _ = new MainWindowDriver(this.file.Path);
        MainWindowDriver.Settle(1500); // the attachment scan starts after a second
        Assert.That(Directory.GetDirectories(this.folder), Is.Empty);
    }

    [AvaloniaTest]
    public void AttachmentsFoundOnDiskAreFlagged()
    {
        Transaction market = Find(this.file.Reload(), "Checking", "Market");
        Directory.CreateDirectory(Path.Combine(this.Attachments, "Checking"));
        File.WriteAllText(Path.Combine(this.Attachments, "Checking", market.Id + ".txt"), "receipt");

        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.WaitUntil(() => Find(app.Money, "Checking", "Market").HasAttachment, 5000);
    }

    [AvaloniaTest]
    public void RenamingAnAccountMovesItsAttachmentAndStatementFolders()
    {
        Directory.CreateDirectory(Path.Combine(this.Attachments, "Checking"));
        File.WriteAllText(Path.Combine(this.Attachments, "Checking", "1.txt"), "receipt");
        string statements = Path.Combine(this.folder, "sample.Statements");
        Directory.CreateDirectory(Path.Combine(statements, "Checking"));
        File.WriteAllText(Path.Combine(statements, "Checking", "nov.pdf"), "statement");

        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog => dialog.FindControl<Avalonia.Controls.TextBox>("AccountNameBox")!.Text = "Everyday");
        app.Accounts.ContextMenu!.Items.OfType<Avalonia.Controls.MenuItem>().Single(i => (string?)i.Header == "_Properties…")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        MainWindowDriver.Settle();

        Assert.That(File.Exists(Path.Combine(this.Attachments, "Everyday", "1.txt")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(this.Attachments, "Checking")), Is.False);
        Assert.That(File.Exists(Path.Combine(statements, "Everyday", "nov.pdf")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(statements, "Checking")), Is.False);
    }

    [AvaloniaTest]
    public void AChangedAmountAloneIsMerged()
    {
        string other = Path.Combine(this.folder, "laptop.mmdb");
        File.Copy(this.file.Path, other);
        SqliteDatabase database = new SqliteDatabase { DatabasePath = other };
        database.Create();
        MoneyData m = database.Load(null);
        Find(m, "Credit Card", "Market").Amount = -46.00m;
        m.Save(database);

        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.AnswerNextDialog("OK");
        FileImport import = Import(app, other);
        Assert.That(Find(app.Money, "Credit Card", "Market").Amount, Is.EqualTo(-46.00m), "WPF only copies an amount along with another change");
        Assert.That(import.TransactionCount, Is.EqualTo(1));
    }
}
