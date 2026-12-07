using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Importers;
using Walkabout.Ofx;
using Walkabout.Views.Controls;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Importing;

/// <summary>
/// File > Import: brings QIF, OFX/QFX and MyMoney XML files into the open file with the WPF app's importers, and
/// collects what happened to each file and account in <see cref="Results"/> (shown in the download pane, as in WPF).
/// CSV files and merging another .mmdb are not ported yet.
/// </summary>
public sealed class FileImport
{
    private readonly MoneyData money;
    private readonly Func<MoneyData, Account?, string?, Task<Account?>> pickAccount;

    /// <summary>The extensions <see cref="ImportAsync"/> accepts, lower case with the dot.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".qif", ".ofx", ".qfx", ".xml"];

    /// <summary>
    /// Imports into <paramref name="money"/>. <paramref name="pickAccount"/> asks which account a file goes into (the
    /// unknown account it names, and a prompt); null picks <see cref="SelectAccountDialog.PickAsync"/>.
    /// </summary>
    public FileImport(MoneyData money, Func<MoneyData, Account?, string?, Task<Account?>>? pickAccount = null)
    {
        this.money = money;
        this.pickAccount = pickAccount ?? SelectAccountDialog.PickAsync;
    }

    /// <summary>One entry per file or account imported, with its count, message or error.</summary>
    public List<DownloadData> Results { get; } = [];

    /// <summary>Transactions added, over every file.</summary>
    public int TransactionCount { get; private set; }

    /// <summary>The last account imported into, to show afterwards (as WPF does), or null.</summary>
    public Account? LastAccount { get; private set; }

    /// <summary>
    /// Imports <paramref name="files"/>: QIF files one at a time (each asks for its account; cancelling stops the QIF
    /// files), then the OFX/QFX files, then the XML files, in the order given within each kind.
    /// </summary>
    public async Task ImportAsync(IEnumerable<string> files)
    {
        List<string> list = files.ToList();
        foreach (string file in list.Where(f => !Extensions.Contains(Extension(f))))
        {
            this.Results.Add(Error(file, $"Unrecognized file extension {Extension(file)}, expecting .qif, .ofx, .qfx or .xml"));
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
