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
/// WPF). Merging another .mmdb is not ported yet.
/// </summary>
public sealed class FileImport
{
    private readonly MoneyData money;
    private readonly Func<MoneyData, Account?, string?, Task<Account?>> pickAccount;
    private readonly string? databaseFolder;
    private readonly StockQuoteCache? quoteCache;

    /// <summary>The extensions <see cref="ImportAsync"/> accepts, lower case with the dot.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".qif", ".ofx", ".qfx", ".csv", ".xml"];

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

    /// <summary>One entry per file or account imported, with its count, message or error.</summary>
    public List<DownloadData> Results { get; } = [];

    /// <summary>Transactions added, over every file.</summary>
    public int TransactionCount { get; private set; }

    /// <summary>The last account imported into, to show afterwards (as WPF does), or null.</summary>
    public Account? LastAccount { get; private set; }

    /// <summary>
    /// Imports <paramref name="files"/>: QIF files one at a time (each asks for its account; cancelling stops the QIF
    /// files), then the OFX/QFX files, then the CSV files, then the XML files, in the order given within each kind.
    /// </summary>
    public async Task ImportAsync(IEnumerable<string> files)
    {
        List<string> list = files.ToList();
        foreach (string file in list.Where(f => !Extensions.Contains(Extension(f))))
        {
            this.Results.Add(Error(file, $"Unrecognized file extension {Extension(file)}, expecting .qif, .ofx, .qfx, .csv or .xml"));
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
