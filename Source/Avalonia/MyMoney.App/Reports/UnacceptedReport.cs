using System;
using System.Threading.Tasks;
using Avalonia.Media;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// Every unaccepted transaction of the open accounts, grouped by account, with a count at the end.
/// Ported from the WPF UnacceptedReport.
/// </summary>
public sealed class UnacceptedReport : Report
{
    /// <summary>Creates the report over <paramref name="money"/>.</summary>
    public UnacceptedReport(MoneyData money)
        : base(money)
    {
    }

    /// <inheritdoc />
    public override Task Generate(ReportWriter writer)
    {
        writer.WriteHeading("Unaccepted Transactions");

        int count = 0;
        foreach (Account a in this.Money.Accounts.GetAccounts(true))
        {
            if (a.IsClosed)
            {
                continue;
            }

            bool first = true;
            foreach (Transaction t in this.Money.Transactions.GetTransactionsFrom(a))
            {
                if (!t.Unaccepted)
                {
                    continue;
                }
                count++;
                if (first)
                {
                    writer.WriteHeading(a.Name);
                    writer.StartTable();

                    writer.StartColumnDefinitions();
                    foreach (double minWidth in new double[] { 100, 300, 120 })
                    {
                        writer.WriteColumnDefinition(minWidth.ToString(System.Globalization.CultureInfo.InvariantCulture), minWidth, double.MaxValue);
                    }
                    writer.EndColumnDefinitions();

                    writer.StartHeaderRow();
                    foreach (string header in new string[] { "Date", "Payee/Category/Memo", "Amount" })
                    {
                        writer.StartCell();
                        writer.WriteParagraph(header);
                        writer.EndCell();
                    }
                    writer.EndHeaderRow();

                    first = false;
                }
                WriteRow(writer, t.Date.ToShortDateString(), t.PayeeName ?? string.Empty, t.Amount.ToString("C"));
                if (!string.IsNullOrEmpty(t.Memo))
                {
                    WriteRow(writer, string.Empty, t.Memo, string.Empty);
                }
            }

            if (!first)
            {
                writer.EndTable();
            }
        }

        writer.WriteParagraph($"Found {count} unaccepted transactions", FontStyle.Italic, FontWeight.Normal, ReportWriter.GrayBrush);

        this.WriteTrailer(writer, DateTime.Today);
        return Task.CompletedTask;
    }

    private static void WriteRow(ReportWriter writer, string col1, string col2, string col3)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteParagraph(col1);
        writer.EndCell();

        writer.StartCell();
        writer.WriteParagraph(col2);
        writer.EndCell();

        writer.StartCell();
        writer.WriteParagraph(col3);
        writer.EndCell();
        writer.EndRow();
    }
}
