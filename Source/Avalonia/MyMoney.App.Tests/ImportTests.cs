using System.Runtime.Serialization;
using System.Xml;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using MyMoney.App.Importing;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.Importers;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>File > Import: OFX/QFX, QIF and MyMoney XML files, the account picker and the results pane.</summary>
public class ImportTests
{
    private SampleFile file = null!;
    private string folder = null!;

    /// <summary>The sample file, with Checking's account number set to 1234 (the number the OFX statement names).</summary>
    [SetUp]
    public void CreateFile()
    {
        this.file = new SampleFile(m => m.Accounts.FindAccount("Checking").AccountId = "1234");
        this.folder = Path.GetDirectoryName(this.file.Path)!;
    }

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    /// <summary>A bank statement for account <paramref name="accountId"/>: Coffee Shop -42.10 on 2026-11-25 and Refund 15.00 on 2026-11-28.</summary>
    private string WriteOfx(string name, string accountId)
    {
        string path = Path.Combine(this.folder, name);
        File.WriteAllText(path, $"""
            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102
            SECURITY:NONE
            ENCODING:USASCII
            CHARSET:1252
            COMPRESSION:NONE
            OLDFILEUID:NONE
            NEWFILEUID:NONE

            <OFX>
            <SIGNONMSGSRSV1><SONRS><STATUS><CODE>0<SEVERITY>INFO</STATUS><DTSERVER>20261201<LANGUAGE>ENG</SONRS></SIGNONMSGSRSV1>
            <BANKMSGSRSV1><STMTTRNRS><TRNUID>1<STATUS><CODE>0<SEVERITY>INFO</STATUS>
            <STMTRS><CURDEF>USD<BANKACCTFROM><BANKID>123<ACCTID>{accountId}<ACCTTYPE>CHECKING</BANKACCTFROM>
            <BANKTRANLIST><DTSTART>20261101<DTEND>20261201
            <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261125<TRNAMT>-42.10<FITID>A1<NAME>Coffee Shop</STMTTRN>
            <STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20261128<TRNAMT>15.00<FITID>A2<NAME>Refund</STMTTRN>
            </BANKTRANLIST>
            <LEDGERBAL><BALAMT>100.00<DTASOF>20261201</LEDGERBAL>
            </STMTRS></STMTTRNRS></BANKMSGSRSV1>
            </OFX>
            """);
        return path;
    }

    private static FileImport Import(MainWindowDriver app, IReadOnlyList<string> paths, Func<MoneyData, Account?, string?, Task<Account?>>? pick = null)
    {
        Task<FileImport?> task = app.Window.ImportFilesAsync(paths, pick);
        MainWindowDriver.WaitUntil(() => task.IsCompleted);
        return task.Result!;
    }

    private static List<Transaction> Downloaded(MoneyData money, string account) =>
        money.Transactions.GetTransactionsFrom(money.Accounts.FindAccount(account)).Where(t => !string.IsNullOrEmpty(t.FITID)).OrderBy(t => t.Date).ToList();

    [AvaloniaTest]
    public void OfxStatementGoesToTheAccountWithItsNumberAndShowsTheResults()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string ofx = this.WriteOfx("statement.ofx", "1234");

        FileImport import = Import(app, [ofx]);

        List<Transaction> added = Downloaded(app.Money, "Checking");
        Assert.That(added.Select(t => (t.PayeeName, t.Amount, t.Date.ToString("yyyy-MM-dd"), t.Unaccepted)), Is.EqualTo(new[]
        {
            ("Coffee Shop", -42.10m, "2026-11-25", true), ("Refund", 15.00m, "2026-11-28", true),
        }));
        Assert.That(import.TransactionCount, Is.EqualTo(2));
        Assert.That(app.Status, Is.EqualTo("Loaded 2 transactions"));

        DownloadView pane = app.Get<DownloadView>("DownloadPane");
        Assert.That(pane.IsVisible, Is.True, "OFX results are shown, as in WPF's download tab");
        DownloadData fileEntry = pane.Entries.Single();
        Assert.That(fileEntry.Caption, Is.EqualTo("statement.ofx"));
        Assert.That(fileEntry.Children.Select(c => (c.Caption, c.Added.Count, c.IsError)), Is.EqualTo(new[] { ("Checking", 2, false) }));
        Assert.That(File.Exists(Path.Combine(this.folder, "Logs", "statement.xml")), Is.True, "a copy goes to Logs next to the file, as in WPF");

        // picking the account shows its transactions
        TreeView tree = app.Get<TreeView>("DownloadTree");
        tree.SelectedItem = fileEntry.Children[0];
        MainWindowDriver.Settle();
        Assert.That(app.Get<TransactionsView>("Transactions").IsVisible, Is.True);
        Assert.That(app.Get<TransactionsView>("Transactions").Account?.Name, Is.EqualTo("Checking"));

        // the same statement again adds nothing
        FileImport again = Import(app, [ofx]);
        Assert.That(again.TransactionCount, Is.EqualTo(0));
        Assert.That(Downloaded(app.Money, "Checking"), Has.Count.EqualTo(2));

        app.Click("SaveButton");
        Assert.That(Downloaded(this.file.Reload(), "Checking"), Has.Count.EqualTo(2));
    }

    [AvaloniaTest]
    public void UnknownAccountNumberAsksForTheAccountAndRemembersTheAnswer()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string ofx = this.WriteOfx("card.qfx", "9999");

        string? title = null;
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: dialog =>
        {
            title = dialog.Title;
            ListBox list = dialog.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "AccountChoices");
            Assert.That(list.Items.OfType<Account>().Last().Name, Is.EqualTo("Old Savings"), "closed accounts go last");
            list.SelectedItem = list.Items.OfType<Account>().Single(a => a.Name == "Credit Card");
        });
        Import(app, [ofx]);

        Assert.That(title, Is.EqualTo("Select Account for: 9999"));
        Assert.That(Downloaded(app.Money, "Credit Card"), Has.Count.EqualTo(2));
        Assert.That(app.Money.AccountAliases.FindAlias("9999")?.AccountId, Is.EqualTo(app.Money.Accounts.FindAccount("Credit Card").AccountId),
            "an alias remembers the choice");
    }

    [AvaloniaTest]
    public void CancellingTheAccountPickerSkipsTheStatement()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        int before = app.Money.Transactions.Count;
        MainWindowDriver.AnswerNextDialog("_Cancel");
        FileImport import = Import(app, [this.WriteOfx("other.ofx", "5555")]);
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
        DownloadData cancelled = import.Results.Single().Children.Single();
        Assert.That((cancelled.Caption, cancelled.IsError), Is.EqualTo(("Import cancelled.", true)));
    }

    [AvaloniaTest]
    public void AddingANewAccountFromThePicker()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.AnswerNextDialog("_Add new account");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            TextBox name = dialog.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "AccountNameBox");
            Assert.That(name.Text, Is.EqualTo("7777"), "the new account starts from the one in the file");
            name.Text = "Joint Checking";
        });
        Import(app, [this.WriteOfx("joint.ofx", "7777")]);

        Account joint = app.Money.Accounts.FindAccount("Joint Checking");
        Assert.That(joint, Is.Not.Null);
        Assert.That(joint.AccountId, Is.EqualTo("7777"));
        Assert.That(Downloaded(app.Money, "Joint Checking"), Has.Count.EqualTo(2));
        Assert.That(app.Accounts.Items.OfType<Account>().Select(a => a.Name), Does.Contain("Joint Checking"));
    }

    [AvaloniaTest]
    public void QifFileGoesToThePickedAccountAndShowsIt()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string qif = Path.Combine(this.folder, "statement.qif");
        File.WriteAllText(qif, """
            !Type:Bank
            D2026-11-25
            T-42.10
            PCoffee Shop
            LFood:Groceries
            ^
            D2026-11-26
            T-9.99
            PBookstore
            MA novel
            ^
            """);
        Account checking = app.Money.Accounts.FindAccount("Checking");
        int before = app.Money.Transactions.GetTransactionsFrom(checking).Count;
        // "statement" is not an account: decline to create it, then merge into the picked account
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("No", seen);
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        FileImport import = Import(app, [qif], (m, _, _) => Task.FromResult<Account?>(m.Accounts.FindAccount("Checking")));

        Assert.That(seen[0], Does.Contain("\"statement\""));
        Assert.That(seen[1], Does.Contain("\"Checking\""));
        List<Transaction> all = app.Money.Transactions.GetTransactionsFrom(checking).ToList();
        Assert.That(all, Has.Count.EqualTo(before + 2));
        Transaction coffee = all.Single(t => t.PayeeName == "Coffee Shop");
        Assert.That((coffee.Amount, coffee.CategoryName, coffee.Date.ToString("yyyy-MM-dd"), coffee.Unaccepted), Is.EqualTo((-42.10m, "Food:Groceries", "2026-11-25", true)));
        Assert.That(all.Single(t => t.PayeeName == "Bookstore").Memo, Is.EqualTo("A novel"));
        Assert.That(import.TransactionCount, Is.EqualTo(2));
        Assert.That(app.Get<DownloadView>("DownloadPane").IsVisible, Is.False, "a QIF import shows the account, as in WPF");
        Assert.That(app.Get<TransactionsView>("Transactions").Account, Is.EqualTo(checking));
        Assert.That(app.Accounts.SelectedItem, Is.EqualTo(checking));
    }

    /// <summary>
    /// A WPF bug kept as is (the importer is shared): merging into an account with transactions compares its type
    /// with Checking, whatever the file's type, so only Checking and investment accounts can take more QIF data.
    /// </summary>
    [AvaloniaTest]
    public void QifMergeIntoACreditCardIsRefusedAsInWpf()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string qif = Path.Combine(this.folder, "Credit Card.qif");
        File.WriteAllText(qif, "!Type:CCard\nD2026-11-25\nT-5.00\nPKiosk\n^\n");
        int before = app.Money.Transactions.Count;
        FileImport import = Import(app, [qif], (m, _, _) => Task.FromResult<Account?>(m.Accounts.FindAccount("Credit Card")));
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
        Assert.That(import.Results.Single().Message, Does.Contain("doesn't match"));
        Assert.That(app.Get<DownloadView>("DownloadPane").IsVisible, Is.True, "the error is shown");
    }

    [AvaloniaTest]
    public void QifFileNamedAfterAnAccountGoesThere()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string qif = Path.Combine(this.folder, "Checking.qif");
        File.WriteAllText(qif, "!Type:Bank\nD2026-11-25\nT-5.00\nPKiosk\n^\n");
        Import(app, [qif], (m, _, _) => Task.FromResult<Account?>(m.Accounts.FindAccount("Credit Card")));
        Assert.That(app.Money.Transactions.GetTransactionsFrom(app.Money.Accounts.FindAccount("Checking")).Select(t => t.PayeeName), Does.Contain("Kiosk"));
    }

    [AvaloniaTest]
    public void CancellingTheQifAccountStopsTheQifFiles()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        int before = app.Money.Transactions.Count;
        string a = Path.Combine(this.folder, "a.qif");
        File.WriteAllText(a, "!Type:Bank\nD2026-11-25\nT-5.00\nPKiosk\n^\n");
        int asked = 0;
        Import(app, [a, a], (_, _, _) =>
        {
            asked++;
            return Task.FromResult<Account?>(null);
        });
        Assert.That(asked, Is.EqualTo(1));
        Assert.That(app.Money.Transactions.Count, Is.EqualTo(before));
    }

    [AvaloniaTest]
    public void MyMoneyXmlAddsItsAccountAndTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        // an account as the WPF app exports it: <root>, the account, then its transactions
        MoneyData scratch = new MoneyData();
        Account savings = scratch.Accounts.AddAccount("Holiday Fund");
        savings.Type = AccountType.Savings;
        Transaction t = scratch.Transactions.NewTransaction(savings);
        t.Date = new DateTime(2026, 11, 2);
        t.Payee = scratch.Payees.FindPayee("Bank", true);
        t.Amount = 250m;
        scratch.Transactions.AddTransaction(t);
        string xml = Path.Combine(this.folder, "fund.xml");
        using (XmlWriter writer = XmlWriter.Create(xml))
        {
            writer.WriteStartElement("root");
            new DataContractSerializer(typeof(Account)).WriteObject(writer, savings);
            new DataContractSerializer(typeof(Transaction)).WriteObject(writer, t);
            writer.WriteEndElement();
        }

        FileImport import = Import(app, [xml]);

        Account fund = app.Money.Accounts.FindAccount("Holiday Fund");
        Assert.That(fund, Is.Not.Null);
        Assert.That(app.Money.Transactions.GetTransactionsFrom(fund).Select(x => (x.PayeeName, x.Amount)), Is.EqualTo(new[] { ("Bank", 250m) }));
        Assert.That(import.TransactionCount, Is.EqualTo(1));
        Assert.That(app.Get<TransactionsView>("Transactions").Account, Is.EqualTo(fund));
    }

    [AvaloniaTest]
    public void OtherFilesAndBrokenFilesAreReportedInTheResults()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string csv = Path.Combine(this.folder, "data.txt");
        File.WriteAllText(csv, "a,b\n");
        string broken = Path.Combine(this.folder, "broken.ofx");
        File.WriteAllText(broken, "this is not OFX");

        FileImport import = Import(app, [csv, broken]);

        Assert.That(import.Results.Select(r => r.Caption), Is.EqualTo(new[] { "data.txt", "broken.ofx" }));
        Assert.That(import.Results[0].Message, Does.Contain("Unrecognized file extension .txt"));
        Assert.That(import.Results[1].Error, Is.Not.Null);
        Assert.That(app.Get<DownloadView>("DownloadPane").IsVisible, Is.True);
        Assert.That(app.Status, Is.EqualTo("No new transactions"));
    }

    [AvaloniaTest]
    public void ImportIsInTheFileMenuOnceAFileIsOpen()
    {
        MainWindow window = new MainWindow();
        window.Show();
        Assert.That(window.FindControl<MenuItem>("MenuImport")!.IsEnabled, Is.False);
        window.Close();

        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Assert.That(app.Window.FindControl<MenuItem>("MenuImport")!.IsEnabled, Is.True);
    }
}
