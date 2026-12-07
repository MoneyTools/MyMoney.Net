using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Importers;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Importing;

/// <summary>The accounts menu's exports, ported from the WPF AccountsControl: one account, and the list of accounts.</summary>
public static class AccountExport
{
    /// <summary>
    /// Export Account…: asks for a file; .txf writes the account's capital gains for a tax year (after asking which),
    /// anything else the account and its transactions as XML.
    /// </summary>
    public static async Task ExportAccountAsync(MoneyData money, Account account, int fiscalYearStart)
    {
        SaveFileDialog picker = new SaveFileDialog
        {
            Filter = "XML files (*.xml)|*.xml|TXF File (.txf)|*.txf|All files (*.*)|*.*",
            FileName = account.Name + ".xml",
        };
        if (picker.ShowDialog() != true)
        {
            return;
        }
        try
        {
            if (picker.FileName.EndsWith(".txf", StringComparison.OrdinalIgnoreCase))
            {
                TaxReportDialog? options = await TaxReportDialog.AskAsync(fiscalYearStart, showInvestmentsOnly: false);
                if (options != null)
                {
                    DateTime start = options.StartDate;
                    using StreamWriter writer = new StreamWriter(picker.FileName);
                    new TxfExporter(money).ExportCapitalGains(account, writer, start, start.AddYears(1), options.ConsolidateSecuritiesOnDateSold);
                }
            }
            else
            {
                List<object> data = [account, .. money.Transactions.GetTransactionsFrom(account)];
                new Exporters().Export(picker.FileName, data);
            }
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Error Exporting", null, MessageBoxButton.OK, MessageBoxImage.Error));
        }
    }

    /// <summary>Export List…: asks for a CSV file, writes the accounts to it and opens it.</summary>
    public static void ExportListPrompt(MoneyData money)
    {
        SaveFileDialog picker = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "accounts.csv" };
        if (picker.ShowDialog() != true)
        {
            return;
        }
        try
        {
            ExportList(money, picker.FileName);
            InternetExplorer.OpenUrl(IntPtr.Zero, picker.FileName);
        }
        catch (Exception ex)
        {
            MessageBoxEx.Show(ex.Message, "Error Exporting", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Writes every account but category funds, in WPF's columns.</summary>
    public static void ExportList(MoneyData money, string path)
    {
        using StreamWriter writer = new StreamWriter(path);
        writer.WriteLine("Type,Account,Closed,Currency,Balance,LastBalanceDate");
        foreach (Account account in money.Accounts.GetAccounts().Where(a => a.Type != AccountType.CategoryFund))
        {
            string name = CsvStore.CsvSafeString(account.Name);
            string balance = CsvStore.CsvSafeString(account.Balance.ToString("C3"));
            string currency = account.GetCurrency().Symbol;
            writer.WriteLine($"\"{account.Type}\",\"{name}\",\"{account.IsClosed}\",\"{currency}\",\"{balance}\",\"{account.LastBalance}\"");
        }
    }
}
