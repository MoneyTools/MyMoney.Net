using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Media;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The bills expected over the next 12 months, month by month: recurring payments found in the last 5 years of
/// expenses (same payee and category at a regular interval), each predicted forward. Ported from the WPF
/// FutureBillsReport; payees and categories link to their transactions.
/// </summary>
public sealed class FutureBillsReport : Report
{
    /// <summary>Creates the report over <paramref name="money"/>.</summary>
    public FutureBillsReport(MoneyData money)
        : base(money)
    {
    }

    /// <inheritdoc />
    public override Task Generate(ReportWriter writer)
    {
        writer.WriteHeading("Future Bills Report");

        DateTime today = DateTime.Now;
        DateTime start = today.AddYears(-5); // trim data older than 5 years.
        List<Transaction> view = [];
        foreach (Transaction t in this.Money.Transactions.GetAllTransactions())
        {
            if (t.IsDeleted || t.Status == TransactionStatus.Void || t.Account == null ||
                t.Date < start || t.Date > today || t.Payee == null || t.Category == null)
            {
                continue;
            }
            view.Add(t);
        }

        view.Sort(new TransactionComparerByDateDescending());

        // the summary comes first, so predict every month before writing any
        List<MonthRows> months = Predict(today, view);
        decimal total = 0;
        foreach (MonthRows month in months)
        {
            total += month.Total;
        }

        if (total == 0)
        {
            writer.WriteParagraph("No recuring payments found");
        }
        else
        {
            writer.WriteParagraph(string.Format("Total over next 12 months is {0:C}", -total));
            foreach (MonthRows month in months)
            {
                this.WriteMonth(writer, month);
            }
        }

        this.WriteTrailer(writer, DateTime.Today);
        return Task.CompletedTask;
    }

    /// <summary>The predicted payments of each of the 12 months starting with this one.</summary>
    private static List<MonthRows> Predict(DateTime today, List<Transaction> view)
    {
        List<MonthRows> months = [];
        DateTime startDate = new DateTime(today.Year, today.Month, 1);
        DateTime endDate = startDate.AddYears(1);

        IDictionary<string, Payments> recurring = Payments.FindRecurringPayments(view, today);

        while (startDate < endDate)
        {
            MonthRows month = new MonthRows(startDate);
            foreach (Payments payment in recurring.Values)
            {
                DateTime date = payment.NextDate;

                // every payment due up to the end of this month (GetNextPrediction advances NextDate)
                while (date.Year < startDate.Year ||
                    (date.Year == startDate.Year && date.Month <= startDate.Month))
                {
                    double amount = payment.GetNextPrediction();
                    month.Rows.Add(new RowData(date, payment.Payee, payment.Category, amount));
                    month.Total += (decimal)amount;
                    date = payment.NextDate;
                }
            }

            month.Rows.Sort((a, b) => a.Date.CompareTo(b.Date));
            months.Add(month);
            startDate = startDate.AddMonths(1);
        }
        return months;
    }

    private void WriteMonth(ReportWriter writer, MonthRows month)
    {
        writer.WriteHeading(month.Start.ToString("Y"));

        writer.StartTable();
        writer.StartColumnDefinitions();
        foreach (double minWidth in new double[] { 100, 300, 250, 120 })
        {
            writer.WriteColumnDefinition(minWidth.ToString(CultureInfo.InvariantCulture), minWidth, double.MaxValue);
        }
        writer.EndColumnDefinitions();

        writer.StartHeaderRow();
        foreach (string header in new string[] { "Date", "Payee", "Category", "Amount" })
        {
            writer.StartCell();
            writer.WriteParagraph(header);
            writer.EndCell();
        }
        writer.EndHeaderRow();

        decimal intervalTotal = 0;
        foreach (RowData row in month.Rows)
        {
            this.WriteRow(writer, row);
            intervalTotal += (decimal)row.Amount;
        }

        WriteTally(writer, intervalTotal);
        writer.EndTable();
    }

    private static void WriteTally(ReportWriter writer, decimal total)
    {
        writer.StartRow();
        writer.StartCell();
        writer.EndCell();

        writer.StartCell();
        writer.WriteParagraph("Total");
        writer.EndCell();

        writer.StartCell();
        writer.EndCell();

        writer.StartCell();
        writer.WriteParagraph(total.ToString("C"));
        writer.EndCell();
        writer.EndRow();
    }

    private void WriteRow(ReportWriter writer, RowData row)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteParagraph(row.Date.ToShortDateString());
        writer.EndCell();

        writer.StartCell();
        Payee payee = row.Payee;
        writer.WriteHyperlink(payee.Name, FontStyle.Normal, FontWeight.Normal, () => this.NavigateTo(payee));
        writer.EndCell();

        writer.StartCell();
        string category = row.Category;
        writer.WriteHyperlink(category, FontStyle.Normal, FontWeight.Normal, () => this.OnSelectCategory(category));
        writer.EndCell();

        writer.StartCell();
        writer.WriteParagraph(row.Amount.ToString("C"));
        writer.EndCell();
        writer.EndRow();
    }

    private void OnSelectCategory(string category)
    {
        // a split payment's "category" is its payee name, which matches no category: nothing to show then
        Category? found = this.Money.Categories.FindCategory(category);
        if (found != null)
        {
            this.NavigateTo(found);
        }
    }

    private sealed record RowData(DateTime Date, Payee Payee, string Category, double Amount);

    private sealed class MonthRows(DateTime start)
    {
        public DateTime Start { get; } = start;

        public List<RowData> Rows { get; } = [];

        public decimal Total { get; set; }
    }
}
