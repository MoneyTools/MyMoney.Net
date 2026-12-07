using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Dialogs;
using Walkabout.Importers;
using Walkabout.Ofx;
using Walkabout.StockQuotes;
using Walkabout.Utilities;
using Walkabout.Views.Controls;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Importing;

/// <summary>
/// File > Import: brings QIF, OFX/QFX, CSV and MyMoney XML files into the open file with the WPF app's importers,
/// and collects what happened to each file and account in <see cref="Results"/> (shown in the download pane, as in
/// WPF). Merging another .mmdb file (<see cref="MergeMoneyFileAsync"/>) is a separate step, as WPF asks first.
/// </summary>
public sealed class FileImport
{
    private readonly MoneyData money;
    private readonly Func<MoneyData, Account?, string?, Task<Account?>> pickAccount;
    private readonly string? databaseFolder;
    private readonly StockQuoteCache? quoteCache;

    /// <summary>The extensions <see cref="ImportAsync"/> accepts, lower case with the dot.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".qif", ".ofx", ".qfx", ".csv", ".xml", ".mmdb", ".db"];

    /// <summary>
    /// Imports into <paramref name="money"/>. <paramref name="pickAccount"/> asks which account a file goes into (the
    /// unknown account it names, and a prompt); null picks <see cref="SelectAccountDialog.PickAsync"/>.
    /// CSV column mappings are kept in <c>CsvMaps</c> under <paramref name="databaseFolder"/>, as in WPF; brokerage
    /// CSV files price their securities from <paramref name="quoteCache"/>.
    /// </summary>
    public FileImport(MoneyData money, Func<MoneyData, Account?, string?, Task<Account?>>? pickAccount = null,
        string? databaseFolder = null, StockQuoteCache? quoteCache = null)
    {
        this.money = money;
        this.pickAccount = pickAccount ?? SelectAccountDialog.PickAsync;
        this.databaseFolder = databaseFolder;
        this.quoteCache = quoteCache;
    }

    /// <summary>
    /// Where this file's attachments are (WPF's <c>&lt;name&gt;.Attachments</c> folder next to it), for the attachments
    /// of merged transactions; null to skip them.
    /// </summary>
    public string? AttachmentFolder { get; init; }

    /// <summary>One entry per file or account imported, with its count, message or error.</summary>
    public List<DownloadData> Results { get; } = [];

    /// <summary>Transactions added, over every file.</summary>
    public int TransactionCount { get; private set; }

    /// <summary>The last account imported into, to show afterwards (as WPF does), or null.</summary>
    public Account? LastAccount { get; private set; }

    /// <summary>
    /// Imports <paramref name="files"/>: QIF files one at a time (each asks for its account; cancelling stops the QIF
    /// files), then the OFX/QFX files, then the CSV files, then the XML files, then other MyMoney databases (merged
    /// after one warning, as in WPF), in the order given within each kind.
    /// </summary>
    public async Task ImportAsync(IEnumerable<string> files)
    {
        List<string> list = files.ToList();
        foreach (string file in list.Where(f => !Extensions.Contains(Extension(f))))
        {
            this.Results.Add(Error(file, $"Unrecognized file extension {Extension(file)}, expecting .qif, .ofx, .qfx, .csv, .xml or .mmdb"));
        }
        foreach (string file in list.Where(f => Extension(f) == ".qif"))
        {
            if (!await this.ImportQifAsync(file))
            {
                break; // cancelled: WPF stops importing QIF files too
            }
        }
        foreach (string file in list.Where(f => Extension(f) is ".ofx" or ".qfx"))
        {
            this.ImportOfx(file);
        }
        foreach (string file in list.Where(f => Extension(f) == ".csv"))
        {
            await this.ImportCsvAsync(file);
        }
        foreach (string file in list.Where(f => Extension(f) == ".xml"))
        {
            this.ImportXml(file);
        }
        List<string> databases = list.Where(f => Extension(f) is ".mmdb" or ".db").ToList();
        if (databases.Count > 0 && await ConfirmMergeAsync())
        {
            foreach (string file in databases)
            {
                await this.MergeMoneyFileAsync(file);
            }
        }
    }

    private static string Extension(string file) => Path.GetExtension(file).ToLowerInvariant();

    private static DownloadData Error(string file, string message) =>
        new DownloadData(null, Path.GetFileName(file), message) { IsError = true };

    private static DownloadData Error(string file, string message, Exception ex) =>
        new DownloadData(null, Path.GetFileName(file), message) { IsError = true, Error = ex };

    /// <summary>Asks for the account and imports one QIF file; false when the user cancelled.</summary>
    private async Task<bool> ImportQifAsync(string file)
    {
        string prompt = string.Format("Please select the account that you want to import {0} into or click the Add New Account button at the bottom of this window:",
            Path.GetFileName(file));
        Account? selected = await this.pickAccount(this.money, null, prompt);
        if (selected == null)
        {
            return false;
        }
        try
        {
            DownloadControl control = new DownloadControl();
            QifImporter importer = new QifImporter(control, this.money);
            Account? account = importer.Import(selected, file, out int count);
            this.Results.AddRange(control.DownloadEventTree.ItemsSource?.OfType<DownloadData>() ?? []);
            this.TransactionCount += count;
            this.LastAccount = account ?? this.LastAccount;
        }
        catch (Exception ex)
        {
            this.Results.Add(Error(file, "Import error: " + ex.Message, ex));
        }
        return true;
    }

    /// <summary>
    /// Imports one OFX/QFX file, as the WPF import thread does but on this thread: the core's change events update
    /// the views, which only this thread may touch. An account number the file doesn't match asks for the account.
    /// </summary>
    private void ImportOfx(string file)
    {
        DownloadData entry = new DownloadData(null, Path.GetFileName(file), null);
        this.Results.Add(entry);
        OfxRequest ofx = new OfxRequest(null, this.money, (m, template, prompt) => SelectAccountDialog.Pick(m, template, prompt, this.pickAccount));
        try
        {
            XDocument doc;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                doc = ofx.ParseOfxResponse(fs, false, null);
            }
            TrySaveLog(doc, file);
            ofx.ProcessResponse(doc, entry);
            entry.Success = true;
        }
        catch (OperationCanceledException ex)
        {
            entry.Error = ex;
            entry.Message = "Import cancelled";
        }
        catch (Exception ex)
        {
            entry.Error = ex;
            entry.IsError = true;
            entry.Message = "Error loading file";
        }
        foreach (DownloadData child in entry.Children)
        {
            this.TransactionCount += child.Added.Count;
            this.LastAccount = child.Account ?? this.LastAccount;
        }
    }

    /// <summary>Keeps a copy of the parsed file in the OFX log folder (passwords blanked), as WPF does.</summary>
    private static void TrySaveLog(XDocument doc, string file)
    {
        try
        {
            OfxRequest.SaveLog(doc, Path.GetFileNameWithoutExtension(file) + ".xml");
        }
        catch (Exception)
        {
            // only a diagnostic copy
        }
    }

    /// <summary>
    /// Imports one CSV file with the WPF controller: a file with an "Account Number" column is split by account
    /// (an unknown number asks for the account; skipping it skips its rows); any other file asks for the account
    /// first. The first import of a layout asks how its columns map to transaction fields (<see cref="CsvMapDialog"/>),
    /// and the answer is kept per account for next time.
    /// </summary>
    private async Task ImportCsvAsync(string file)
    {
        Func<MoneyData, Account, string, Account>? saved = AccountHelper.Handler;
        // cancelling the one account a whole file goes into (no account to start from) cancels the file; the WPF
        // controller would go on with no account and fail
        AccountHelper.Handler = (m, template, prompt) =>
            SelectAccountDialog.Pick(m, template, prompt, this.pickAccount) ?? (template == null ? throw new UserCanceledException("User cancelled") : null!);
        try
        {
            DownloadControl control = new DownloadControl();
            CsvImportController controller = new CsvImportController(control, this.money, this.databaseFolder, this.quoteCache);
            int count = await controller.ImportCsv(file);
            this.TransactionCount += count;
            List<DownloadData> entries = control.DownloadEventTree.ItemsSource?.OfType<DownloadData>().ToList() ?? [];
            this.Results.AddRange(entries);
            this.LastAccount = control.SelectedEntry?.Account ?? entries.LastOrDefault(e => e.Account != null)?.Account ?? this.LastAccount;
        }
        finally
        {
            AccountHelper.Handler = saved;
        }
    }

    /// <summary>The fields a CSV file can map to in <paramref name="account"/>: investment ones for brokerage and retirement accounts.</summary>
    private static string[] CsvFields(Account account) =>
        account.Type is AccountType.Brokerage or AccountType.Retirement ? CsvTransactionImporter.BrokerageAccountFields : CsvTransactionImporter.BankAccountFields;

    /// <summary>The saved CSV column mapping of <paramref name="account"/> (empty if none), in WPF's <c>CsvMaps</c> folder.</summary>
    public static CsvMap LoadCsvMap(string? databaseFolder, Account account)
    {
        if (string.IsNullOrEmpty(databaseFolder))
        {
            return new CsvMap();
        }
        string dir = Path.Combine(databaseFolder, "CsvMaps");
        Directory.CreateDirectory(dir);
        return CsvMap.Load(Path.Combine(dir, account.Id + ".xml"));
    }

    /// <summary>Whether <paramref name="account"/> has a saved CSV mapping (reads only; creates no folder).</summary>
    public static bool HasCsvMap(string? databaseFolder, Account account)
    {
        string? file = string.IsNullOrEmpty(databaseFolder) ? null : Path.Combine(databaseFolder, "CsvMaps", account.Id + ".xml");
        try
        {
            return file != null && File.Exists(file) && CsvMap.Load(file).Fields is { Count: > 0 };
        }
        catch (Exception)
        {
            return false; // an unreadable map: as if there were none
        }
    }

    /// <summary>
    /// The account list's Import CSV: one CSV file into <paramref name="account"/>, as WPF does. A file with an
    /// "Account" column belongs to File > Import and is refused.
    /// </summary>
    public async Task ImportCsvIntoAsync(Account account, string file)
    {
        DownloadData data = new DownloadData(null, account, string.Empty);
        this.Results.Add(data);
        try
        {
            CsvDocument csv = CsvDocument.Load(file);
            if (csv.Headers.Contains("Account"))
            {
                throw new InvalidOperationException("The CSV file contains an 'Account' column but you are importing into a specific account. " +
                    "Please use File/Import instead.");
            }
            CsvMap map = LoadCsvMap(this.databaseFolder, account);
            CsvTransactionImporter importer = new CsvTransactionImporter(this.money, account, map, data, CsvFields(account), this.quoteCache);
            int count = importer.Import(csv);
            data.Message = count > 0 ? $"Downloaded {count} transactions" : null;
            await importer.Commit();
            data.Success = true;
            if (map.FileName != null)
            {
                map.Save();
            }
            await this.money.Rebalance(account);
            this.TransactionCount += count;
            this.LastAccount = account;
        }
        catch (UserCanceledException)
        {
            this.Results.Remove(data);
        }
        catch (Exception ex)
        {
            data.Error = ex;
            data.IsError = true;
            data.Message = ex.Message;
        }
    }

    /// <summary>
    /// The account list's Edit CSV Mapping: shows <paramref name="account"/>'s saved mapping and saves the changes.
    /// Returns false when there is none or the user cancelled.
    /// </summary>
    public static bool EditCsvMap(MoneyData money, Account account, string? databaseFolder, StockQuoteCache? quoteCache)
    {
        CsvMap map = LoadCsvMap(databaseFolder, account);
        if (map.Fields == null || map.Fields.Count == 0)
        {
            return false;
        }
        try
        {
            new CsvTransactionImporter(money, account, map, new DownloadData(null, account, string.Empty), CsvFields(account), quoteCache).EditCsvMap(null);
            return true;
        }
        catch (UserCanceledException)
        {
            return false;
        }
    }

    /// <summary>WPF's warning before merging databases; true to go on.</summary>
    private static async Task<bool> ConfirmMergeAsync() =>
        await MessageDialog.ShowAsync(new Walkabout.Utilities.MessageRequest(
            "Merging money databases only works if both started with the same state and you just want to merge the deltas.  Do you want to continue?",
            "Merge Warning", null, System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Hand)) == System.Windows.MessageBoxResult.OK;

    /// <summary>
    /// Merges another MyMoney database into this one, as WPF's MoneyFileImportDialog does: for each open account of
    /// that file, a transaction with the same id here takes its changes, and any other transaction is added to the
    /// account of the same name. Their attachments come along; statements do not yet (reported in the results).
    /// It only makes sense when both files started from the same state, which the caller asks first.
    /// </summary>
    public async Task MergeMoneyFileAsync(string file)
    {
        string path = Path.GetFullPath(file);
        MoneyData other;
        try
        {
            other = await Task.Run(() =>
            {
                SqliteDatabase database = new SqliteDatabase { DatabasePath = path };
                database.Create();
                if (database.UpgradeRequired)
                {
                    throw new InvalidOperationException("This file uses an older format and needs an upgrade, which this app cannot do yet.");
                }
                return database.Load(new QuietStatus());
            });
        }
        catch (Exception ex)
        {
            this.Results.Add(Error(file, "Error: " + ex.Message, ex));
            return;
        }

        string otherAttachments = MainWindow.AttachmentFolder(path);
        Walkabout.Attachments.AttachmentManager? from = Directory.Exists(otherAttachments)
            ? new Walkabout.Attachments.AttachmentManager(other) { AttachmentDirectory = otherAttachments }
            : null;
        Walkabout.Attachments.AttachmentManager? to = this.AttachmentFolder != null
            ? new Walkabout.Attachments.AttachmentManager(this.money) { AttachmentDirectory = this.AttachmentFolder }
            : null;

        foreach (Account account in other.Accounts.GetAccounts().Where(a => !a.IsClosed).ToList())
        {
            this.MergeAccount(other, account, from, to);
        }
        if (Directory.Exists(MainWindow.StatementsFolder(path)))
        {
            this.Results.Add(new DownloadData(null, Path.GetFileName(file), "Statements were not merged: not supported here yet") { IsError = true });
        }
    }

    /// <summary>Merges one account's transactions (WPF's MoneyFileImportDialog.ImportAccount).</summary>
    private void MergeAccount(MoneyData other, Account account, Walkabout.Attachments.AttachmentManager? from, Walkabout.Attachments.AttachmentManager? to)
    {
        IList<Transaction> transactions = other.Transactions.GetTransactionsFrom(account);
        List<string> errors = [];
        List<Transaction> added = [];
        int modified = 0;

        void CopyAttachments(Transaction source, Transaction target)
        {
            if (from != null && to != null)
            {
                List<string> files = from.GetAttachments(source);
                // WPF passes the other file's transaction here, so the copies are named after its id; these go to
                // the transaction that was actually updated or added
                to.ImportAttachments(target, files);
            }
        }

        this.money.BeginUpdate(this);
        try
        {
            List<Transaction> newTransactions = [];
            foreach (Transaction t in transactions)
            {
                try
                {
                    Transaction u = this.money.Transactions.FindTransactionById(t.Id);
                    if (u == null)
                    {
                        newTransactions.Add(t);
                    }
                    else if (!SameValues(u, t) && (MergeKeepingMemo(u, t) | u.Amount != t.Amount))
                    {
                        // WPF copies the amount only when Merge reports another change; an amount alone counts here
                        modified++;
                        added.Add(u);
                        u.Amount = t.Amount; // make the amounts the same
                        CopyAttachments(t, u);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(ex.Message);
                }
            }
            // last, so new ids don't get confused with the ones being matched
            foreach (Transaction t in newTransactions)
            {
                try
                {
                    Account target = this.money.Accounts.FindAccount(t.AccountName)
                        ?? throw new InvalidOperationException("Cannot import transaction to missing account: " + t.AccountName);
                    Transaction u = this.money.Transactions.NewTransaction(target);
                    MergeKeepingMemo(u, t);
                    modified++;
                    added.Add(u);
                    this.money.Transactions.Add(u);
                    u.Amount = t.Amount;
                    CopyAttachments(t, u);
                }
                catch (Exception ex)
                {
                    errors.Add(ex.Message);
                }
            }
        }
        finally
        {
            this.money.EndUpdate();
        }

        Account? mine = this.money.Accounts.FindAccount(account.Name);
        DownloadData entry = mine != null
            ? new DownloadData(null, mine, modified > 0 ? $"Merged {modified} transactions" : null)
            : new DownloadData(null, account.Name, modified > 0 ? $"Merged {modified} transactions" : "No account with this name here");
        foreach (Transaction t in added)
        {
            entry.AddItem(t);
        }
        if (errors.Count > 0)
        {
            entry.IsError = true;
            entry.Message = string.Join(Environment.NewLine, errors.Distinct());
        }
        entry.Success = errors.Count == 0;
        this.Results.Add(entry);
        this.TransactionCount += modified;
        if (modified > 0 && mine != null)
        {
            this.LastAccount = mine;
            _ = this.money.Rebalance(mine);
        }
    }

    /// <summary>
    /// Whether <paramref name="mine"/> already has <paramref name="theirs"/>'s values. Such a transaction is left alone:
    /// the core's Merge would still stamp it (MergeDate, OriginalPayee) and could rewrite its memo.
    /// </summary>
    private static bool SameValues(Transaction mine, Transaction theirs) =>
        mine.Date == theirs.Date && mine.Amount == theirs.Amount && mine.SalesTax == theirs.SalesTax
        && mine.PayeeName == theirs.PayeeName && mine.CategoryName == theirs.CategoryName
        && (mine.Memo ?? string.Empty) == (theirs.Memo ?? string.Empty) && (mine.Number ?? string.Empty) == (theirs.Number ?? string.Empty)
        && mine.Status == theirs.Status && mine.Unaccepted == theirs.Unaccepted && (mine.FITID ?? string.Empty) == (theirs.FITID ?? string.Empty)
        && mine.IsSplit == theirs.IsSplit && (!mine.IsSplit || SameSplits(mine.Splits, theirs.Splits))
        && (mine.Transfer?.Transaction.Account.Name) == (theirs.Transfer?.Transaction.Account.Name)
        && SameInvestment(mine.Investment, theirs.Investment);

    /// <summary>Whether both have the same splits (matched by id, as the core's Merge matches them).</summary>
    private static bool SameSplits(Splits mine, Splits theirs)
    {
        List<Split> a = mine.GetSplits().ToList();
        List<Split> b = theirs.GetSplits().ToList();
        return a.Count == b.Count && b.All(o => mine.FindSplit(o.Id) is Split s
            && s.Amount == o.Amount && s.CategoryName == o.CategoryName && s.PayeeName == o.PayeeName
            && (s.Memo ?? string.Empty) == (o.Memo ?? string.Empty)
            && (s.Transfer?.Transaction.AccountName) == (o.Transfer?.Transaction.AccountName));
    }

    private static bool SameInvestment(Investment? mine, Investment? theirs) =>
        mine == null || theirs == null
            ? mine == null && theirs == null
            : mine.Security?.Name == theirs.Security?.Name && mine.Type == theirs.Type && mine.TradeType == theirs.TradeType
              && mine.Units == theirs.Units && mine.UnitPrice == theirs.UnitPrice && mine.Commission == theirs.Commission
              && mine.Fees == theirs.Fees && mine.Load == theirs.Load && mine.Taxes == theirs.Taxes
              && mine.TaxExempt == theirs.TaxExempt && mine.Withholding == theirs.Withholding;

    /// <summary>
    /// The core's Transaction.Merge, without one of its side effects: when the memo here is empty it compares payees
    /// by reference, and a payee from another file never matches, so the payee's name becomes the memo. When the
    /// other file has no memo either, the memo stays empty here. Returns what Merge returns.
    /// </summary>
    private static bool MergeKeepingMemo(Transaction mine, Transaction theirs)
    {
        bool hadNoMemo = string.IsNullOrEmpty(mine.Memo);
        bool changed = mine.Merge(theirs);
        if (hadNoMemo && string.IsNullOrEmpty(theirs.Memo) && !string.IsNullOrEmpty(mine.Memo) && mine.Memo == theirs.PayeeName)
        {
            mine.Memo = null;
        }
        return changed;
    }

    /// <summary>Progress from loading the other file: not shown.</summary>
    private sealed class QuietStatus : IStatusService
    {
        public void ShowOutput(string text) { }
        public void ShowMessage(string text) { }
        public void ShowProgress(int min, int max, int value) { }
        public void ShowProgress(string message, int min, int max, int value) { }
    }

    /// <summary>Imports a MyMoney XML file (accounts and transactions, as exported by the WPF app).</summary>
    private void ImportXml(string file)
    {
        try
        {
            XmlImporter importer = new XmlImporter(this.money, null);
            int count = importer.Import(file);
            this.TransactionCount += count;
            Account? account = importer.LastAccount;
            this.LastAccount = account ?? this.LastAccount;
            this.Results.Add(account != null
                ? new DownloadData(null, account, $"Imported {count} transactions") { Success = true }
                : new DownloadData(null, Path.GetFileName(file), $"Imported {count} transactions") { Success = true });
        }
        catch (Exception ex)
        {
            this.Results.Add(Error(file, "Import error: " + ex.Message, ex));
        }
    }
}
