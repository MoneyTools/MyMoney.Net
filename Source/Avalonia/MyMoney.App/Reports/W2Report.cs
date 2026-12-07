using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.Taxes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// Estimated W2 and other tax forms for a (fiscal) year: for each tax form, the totals of the categories linked to its
/// tax categories (from paycheck splits, say). A total links to its transactions. Ported from the WPF W2Report.
/// </summary>
public sealed class W2Report : Report
{
    private readonly TaxCategoryCollection taxCategories = new TaxCategoryCollection();
    private Dictionary<Category, List<Transaction>> transactionsByCategory = [];

    /// <summary>Creates the report for the latest tax year with transactions.</summary>
    /// <param name="money">The data.</param>
    /// <param name="fiscalYearStart">The month the fiscal year starts (0 for January), from the database settings.</param>
    public W2Report(MoneyData money, int fiscalYearStart = 0)
        : base(money)
    {
        this.FiscalYearStart = fiscalYearStart;
        var (_, lastYear) = money.Transactions.GetTaxYearRange(fiscalYearStart);
        this.SetYear(lastYear);
    }

    /// <summary>The month the fiscal year starts: 0 for January, 6 for July...</summary>
    public int FiscalYearStart { get; }

    /// <summary>The first day of the reported year.</summary>
    public DateTime StartDate { get; private set; }

    /// <summary>The day after the reported year.</summary>
    public DateTime EndDate { get; private set; }

    /// <summary>Reports on <paramref name="year"/> (see <see cref="TaxReport.SetYear"/>).</summary>
    public void SetYear(int year)
    {
        (this.StartDate, this.EndDate) = TaxReport.GetYearRange(year, this.FiscalYearStart);
    }

    /// <inheritdoc />
    public override Control? CreateOptions()
    {
        var (firstYear, lastYear) = this.Money.Transactions.GetTaxYearRange(this.FiscalYearStart);
        ComboBox years = TaxReport.CreateYearPicker(firstYear, lastYear, this.FiscalYearStart, this.StartDate, this.EndDate);
        years.SelectionChanged += (_, _) =>
        {
            if (years.SelectedItem is string label && TaxReport.ParseYear(label) is int year)
            {
                this.SetYear(year);
                this.Regenerate();
            }
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { TaxReport.Label("Fiscal year:"), years },
        };
    }

    /// <inheritdoc />
    public override Task Generate(ReportWriter writer)
    {
        this.transactionsByCategory = [];
        ICollection<Transaction> transactions = this.Money.Transactions.GetAllTransactionsByDate();

        writer.WriteHeading("W2 Tax Report For Financial Year " + this.StartDate.Year);
        this.WriteCurrencyHeading(writer, this.DefaultCurrency);

        bool empty = true;
        foreach (TaxForm form in this.taxCategories.GetForms())
        {
            if (this.GenerateForm(form, writer, transactions))
            {
                empty = false;
            }
        }

        if (empty)
        {
            writer.WriteParagraph("You have not associated any of your categories with Tax Categories.  See the Category Properties dialog for more information.");
        }

        this.WriteTrailer(writer, DateTime.Today);
        return Task.CompletedTask;
    }

    private bool Summarize(Dictionary<Category, decimal> byCategory, Transaction t)
    {
        bool found = false;
        if (t.IsSplit)
        {
            foreach (Split s in t.Splits)
            {
                Category c = s.Category;
                if (c != null && byCategory.TryGetValue(c, out decimal total))
                {
                    found = true;
                    byCategory[c] = total + s.Amount;
                    this.GroupTransactions(t, c);
                }
            }
        }
        else if (t.Category != null)
        {
            Category c = t.Category;
            if (byCategory.TryGetValue(c, out decimal total))
            {
                byCategory[c] = total + t.Amount;
                this.GroupTransactions(t, c);
                found = true;
            }
        }
        return found;
    }

    private void GroupTransactions(Transaction t, Category c)
    {
        if (!this.transactionsByCategory.TryGetValue(c, out List<Transaction>? transactions))
        {
            transactions = [];
            this.transactionsByCategory[c] = transactions;
        }
        if (!transactions.Contains(t))
        {
            transactions.Add(t);
        }
    }

    private bool GenerateForm(TaxForm form, ReportWriter writer, ICollection<Transaction> transactions)
    {
        Dictionary<Category, decimal> byCategory = [];

        // a tax category can be linked to several categories
        Dictionary<TaxCategory, List<Category>> map = [];
        foreach (TaxCategory tc in form.Categories)
        {
            foreach (Category c in this.Money.Categories.GetCategories())
            {
                if (c.TaxRefNum == tc.RefNum)
                {
                    byCategory[c] = 0M;
                    if (!map.TryGetValue(tc, out List<Category>? list))
                    {
                        list = [];
                        map[tc] = list;
                    }
                    list.Add(c);
                }
            }
        }

        bool found = false;
        foreach (Transaction t in transactions)
        {
            if (t.Transfer != null || t.IsDeleted || t.Status == TransactionStatus.Void)
            {
                continue;
            }
            DateTime date = t.TaxDate;
            if (date >= this.StartDate && date < this.EndDate)
            {
                found |= this.Summarize(byCategory, t);
            }
        }

        if (!found)
        {
            return false;
        }

        writer.WriteHeading("Form " + form.Name);

        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("20", 20, 20); // expander
        writer.WriteColumnDefinition("300", 300, 300); // category name
        // the WPF report gave this column a max width of 0, which WPF ignored but would collapse a grid column
        writer.WriteColumnDefinition("100", 100, 100); // value
        writer.EndColumnDefinitions();

        foreach (TaxCategory tc in form.Categories)
        {
            if (!map.TryGetValue(tc, out List<Category>? list))
            {
                continue;
            }
            if (list.Count > 1)
            {
                decimal total = 0;
                foreach (Category c in list)
                {
                    total += byCategory[c];
                }
                if (total != 0)
                {
                    writer.StartExpandableRowGroup();

                    // the total, with the expander
                    writer.StartRow();
                    writer.StartCell();
                    writer.WriteParagraph(tc.Name);
                    writer.EndCell();
                    writer.StartCell();
                    writer.WriteNumber(total.ToString("N0"));
                    writer.EndCell();
                    writer.EndRow();

                    foreach (Category c in list)
                    {
                        decimal v = byCategory[c];
                        if (v != 0)
                        {
                            writer.StartRow();
                            writer.StartCell();
                            writer.WriteParagraph("    " + c.GetFullName());
                            writer.EndCell();
                            writer.StartCell();
                            this.WriteLinkedNumber(writer, v.ToString("N0"), c);
                            writer.EndCell();
                            writer.EndRow();
                        }
                    }

                    writer.EndExpandableRowGroup();
                }
            }
            else if (list.Count == 1)
            {
                Category c = list[0];
                decimal v = byCategory[c];
                if (v != 0)
                {
                    writer.StartRow();
                    writer.StartCell(); // no expander
                    writer.EndCell();
                    writer.StartCell();
                    writer.WriteParagraph(tc.Name);
                    writer.EndCell();
                    writer.StartCell();
                    this.WriteLinkedNumber(writer, v.ToString("N0"), c);
                    writer.EndCell();
                    writer.EndRow();
                }
            }
        }
        writer.EndTable();
        return true;
    }

    /// <summary>
    /// A number that shows the transactions of <paramref name="category"/> behind it when clicked (the WPF report made
    /// the number's paragraph clickable). It is built here rather than with <see cref="ReportWriter.WriteHyperlink"/>
    /// so it stays right aligned like the other numbers.
    /// </summary>
    private void WriteLinkedNumber(ReportWriter writer, string number, Category category)
    {
        TextBlock link = new TextBlock
        {
            Text = number,
            Foreground = ReportWriter.HyperlinkBrush,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextAlignment = TextAlignment.Right,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        link.PointerEntered += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.PointerExited += (_, _) => link.TextDecorations = null;
        link.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                this.ShowTransactions(category);
            }
        };
        writer.WriteElement(link);
    }

    /// <summary>Shows the transactions behind <paramref name="category"/>'s total in the last generated report.</summary>
    internal void ShowTransactions(Category category)
    {
        if (this.transactionsByCategory.TryGetValue(category, out List<Transaction>? transactions))
        {
            this.NavigateTo(new TransactionList(category.GetFullName(), transactions));
        }
    }

    // ---------------------------------------------------------------- remembered options (the file WPF uses)

    /// <summary>Shares <c>Reports/W2ReportState.xml</c> with WPF; Year is the start date's year, as WPF writes it.</summary>
    public class W2ReportState
    {
        public int FiscalYearStart { get; set; }

        public int Year { get; set; }
    }

    /// <inheritdoc />
    protected override object? GetState() => new W2ReportState { FiscalYearStart = this.FiscalYearStart, Year = this.StartDate.Year };

    /// <inheritdoc />
    protected override void ApplyState(object state)
    {
        if (state is W2ReportState saved && saved.Year > 0)
        {
            this.SetYear(saved.FiscalYearStart > 0 ? saved.Year + 1 : saved.Year);
        }
    }

}
