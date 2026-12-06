using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.StockQuotes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// Cash flow: money in and out by category over a range of years (or months), one column per interval, with Income,
/// Expenses, Investments and Unknown groups that expand to their categories. Each amount links to the transactions
/// behind it. Ported from the WPF CashFlowReport.
/// </summary>
public sealed class CashFlowReport : Report
{
    /// <summary>The interval option that shows one column per year.</summary>
    public const string ByYears = "By Years";

    /// <summary>The interval option that shows one column per month.</summary>
    public const string ByMonth = "By Month";

    private Dictionary<Category, CashFlowColumns> byCategory = [];
    private List<string> columns = [];
    private CalendarDatePicker? startPicker;
    private CalendarDatePicker? endPicker;
    private bool updatingOptions;

    /// <summary>
    /// Creates the report for the five years up to the end of this one, by year. <paramref name="fiscalYearStart"/> is
    /// the month the fiscal year starts (0 for January, as in the WPF app's database settings).
    /// </summary>
    public CashFlowReport(MoneyData money, int fiscalYearStart = 0)
        : base(money)
    {
        this.ReportDate = DateTime.Today;
        this.FiscalYearStart = Math.Clamp(fiscalYearStart, 0, 11);
        DateTime start = new DateTime(DateTime.Today.Year, this.FiscalYearStart + 1, 1);
        if (this.FiscalYearStart > 0 && start > DateTime.Today)
        {
            // the fiscal year we are in started last calendar year
            start = start.AddYears(-1);
        }
        this.EndDate = start.AddYears(1);
        this.StartDate = start.AddYears(-4); // show 5 years by default
        this.ByYear = true;
    }

    /// <summary>The month the fiscal year starts: 0 for January (calendar years), 6 for July...</summary>
    public int FiscalYearStart { get; set; }

    /// <summary>The first day reported on.</summary>
    public DateTime StartDate { get; set; }

    /// <summary>The day after the last day reported on.</summary>
    public DateTime EndDate { get; set; }

    /// <summary>Whether the columns are years (else months).</summary>
    public bool ByYear { get; set; }

    /// <summary>The currency amounts are shown in, or null or empty for the default one.</summary>
    public string? NormalizedCurrency { get; set; }

    /// <summary>The column headings of the last generation, in order.</summary>
    public IReadOnlyList<string> Columns => this.columns;

    /// <inheritdoc />
    public override Task Generate(ReportWriter writer)
    {
        this.byCategory = [];

        writer.WriteHeading("Cash Flow Report ");
        writer.WriteParagraph("from " + this.StartDate.ToString("d") + " to " + this.EndDate.ToString("d"));

        this.SetDefaultCurrency(writer);

        IList<Transaction> transactions = this.Money.Transactions.GetAllTransactionsByTaxDate();

        this.columns = [];
        DateTime start = this.StartDate;
        while (start < this.EndDate)
        {
            DateTime end = this.ByYear ? start.AddYears(1) : start.AddMonths(1);
            string columnName = start.ToString("MM/yyyy");
            if (this.ByYear)
            {
                columnName = this.FiscalYearStart == 0 ? start.Year.ToString(CultureInfo.InvariantCulture) : "FY" + end.Year.ToString(CultureInfo.InvariantCulture);
            }
            this.columns.Add(columnName);
            this.GenerateColumn(columnName, transactions, start, end);
            start = end;
        }

        this.WriteCurrencyHeading(writer, this.DefaultCurrency);

        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("20", 20, 20); // expander column
        writer.WriteColumnDefinition("300", 300, 300);
        for (int i = 0; i < this.columns.Count; i++)
        {
            writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
        }
        writer.EndColumnDefinitions();

        WriteRow(writer, true, true, string.Empty, this.columns);

        CashFlowColumns columnTotals = new CashFlowColumns();
        this.GenerateGroup(writer, columnTotals, "Income", this.IsIncome);
        this.GenerateGroup(writer, columnTotals, "Expenses", this.IsExpense);
        this.GenerateGroup(writer, columnTotals, "Investments", this.IsInvestment);
        this.GenerateGroup(writer, columnTotals, "Unknown", this.IsUnknown);

        List<decimal> totals = columnTotals.GetOrderedValues(this.columns);
        decimal balance = totals.Sum();
        WriteRow(writer, true, true, "Total", FormatValues(totals));
        writer.EndTable();

        writer.WriteParagraph("Net cash flow for this period is " + this.GetFormattedNormalizedAmount(balance, 0));

        this.WriteTrailer(writer, DateTime.Today);
        return Task.CompletedTask;
    }

    /// <summary>The interval, start and end dates, fiscal year and currency (the WPF report's side panel).</summary>
    public override Control? CreateOptions()
    {
        ComboBox interval = new ComboBox { Name = "CashFlowInterval", ItemsSource = new[] { ByYears, ByMonth }, SelectedIndex = this.ByYear ? 0 : 1 };
        interval.SelectionChanged += (_, _) =>
        {
            bool byYear = (string?)interval.SelectedItem != ByMonth;
            if (byYear != this.ByYear)
            {
                this.ByYear = byYear;
                this.Regenerate();
            }
        };

        this.startPicker = new CalendarDatePicker { Name = "CashFlowStartDate", SelectedDate = this.StartDate };
        this.startPicker.SelectedDateChanged += (_, _) =>
        {
            if (!this.updatingOptions && this.startPicker.SelectedDate is DateTime date && date.Date != this.StartDate)
            {
                this.StartDate = date.Date;
                this.Regenerate();
            }
        };

        this.endPicker = new CalendarDatePicker { Name = "CashFlowEndDate", SelectedDate = this.EndDate };
        this.endPicker.SelectedDateChanged += (_, _) =>
        {
            if (!this.updatingOptions && this.endPicker.SelectedDate is DateTime date && date.Date != this.EndDate)
            {
                this.EndDate = date.Date;
                this.Regenerate();
            }
        };

        ComboBox fiscal = new ComboBox
        {
            Name = "CashFlowFiscalYear",
            ItemsSource = CultureInfo.CurrentCulture.DateTimeFormat.MonthNames.Take(12).ToArray(),
            SelectedIndex = this.FiscalYearStart,
        };
        ToolTip.SetTip(fiscal, "The month the fiscal year starts");
        fiscal.SelectionChanged += (_, _) =>
        {
            if (fiscal.SelectedIndex >= 0 && fiscal.SelectedIndex != this.FiscalYearStart)
            {
                this.SetFiscalYearStart(fiscal.SelectedIndex);
                this.Regenerate();
            }
        };

        List<string> currencies = [string.Empty];
        currencies.AddRange(Enum.GetNames<CurrencyCode>());
        ComboBox currency = new ComboBox
        {
            Name = "CashFlowCurrency",
            ItemsSource = currencies,
            SelectedItem = this.NormalizedCurrency ?? string.Empty,
            MaxDropDownHeight = 400,
        };
        currency.SelectionChanged += (_, _) =>
        {
            string selected = (string?)currency.SelectedItem ?? string.Empty;
            if (selected != (this.NormalizedCurrency ?? string.Empty))
            {
                this.NormalizedCurrency = selected;
                this.Regenerate();
            }
        };

        StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(Label("Interval"));
        panel.Children.Add(interval);
        panel.Children.Add(Label("From"));
        panel.Children.Add(this.startPicker);
        panel.Children.Add(Label("To"));
        panel.Children.Add(this.endPicker);
        panel.Children.Add(Label("Fiscal year starts"));
        panel.Children.Add(fiscal);
        panel.Children.Add(Label("Currency"));
        panel.Children.Add(currency);
        return panel;
    }

    /// <summary>
    /// Changes the fiscal year and moves the start and end dates to its first month, so each year column covers a
    /// whole fiscal year.
    /// </summary>
    private void SetFiscalYearStart(int month)
    {
        int shift = month - this.FiscalYearStart;
        this.FiscalYearStart = month;
        this.StartDate = new DateTime(this.StartDate.Year, this.StartDate.Month, 1).AddMonths(shift);
        this.EndDate = new DateTime(this.EndDate.Year, this.EndDate.Month, 1).AddMonths(shift);
        this.updatingOptions = true;
        try
        {
            if (this.startPicker != null)
            {
                this.startPicker.SelectedDate = this.StartDate;
            }
            if (this.endPicker != null)
            {
                this.endPicker.SelectedDate = this.EndDate;
            }
        }
        finally
        {
            this.updatingOptions = false;
        }
    }

    private static TextBlock Label(string text) => new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private void SetDefaultCurrency(ReportWriter writer)
    {
        if (!string.IsNullOrEmpty(this.NormalizedCurrency))
        {
            Currency? currency = this.Money.Currencies.FindCurrency(this.NormalizedCurrency);
            if (currency == null)
            {
                writer.WriteParagraph(string.Format("Currency {0} not found, please add it using View/Currencies", this.NormalizedCurrency),
                    FontStyle.Normal, FontWeight.Normal, Brushes.Salmon);
            }
            else
            {
                this.DefaultCurrency = currency;
            }
        }
        else
        {
            this.DefaultCurrency = this.Money.Currencies.DefaultCurrency;
        }
    }

    private static bool IsSimilarCategory(CategoryType a, CategoryType b)
    {
        switch (a)
        {
            case CategoryType.None:
                return true;
            case CategoryType.Income:
            case CategoryType.Savings:
                return b == CategoryType.Income || b == CategoryType.Savings;
            case CategoryType.Expense:
                return b == CategoryType.Expense;
            case CategoryType.Reserved:
                return false;
            case CategoryType.Transfer:
                return b == CategoryType.Transfer;
            case CategoryType.Investments:
                return b == CategoryType.Investments;
        }
        return true;
    }

    private void TallyCategory(Transaction t, Category c, Transaction data, string columnName, decimal amount)
    {
        // Let the category bubble up as high as it can go while not flipping from income to expense: "Investments"
        // might have income sub-categories (Investments:Dividends) and expense ones (Investments:Fees).
        if (c.ParentCategory == null || !IsSimilarCategory(c.Type, c.ParentCategory.Type))
        {
            if (!this.byCategory.TryGetValue(c, out CashFlowColumns? columns))
            {
                columns = new CashFlowColumns();
                this.byCategory[c] = columns;
            }
            columns.AddValue(columnName, data, this.GetNormalizedAmount(t.CurrencyNormalizedAmount(amount)));
        }
        else
        {
            this.TallyCategory(t, c.ParentCategory, data, columnName, amount);
        }
    }

    private bool IsExpense(Category c)
    {
        if (c.Type == CategoryType.None && c.ParentCategory != null)
        {
            return this.IsExpense(c.ParentCategory);
        }
        return c.Type == CategoryType.Expense;
    }

    private bool IsIncome(Category c)
    {
        if (c.Type == CategoryType.None && c.ParentCategory != null)
        {
            return this.IsIncome(c.ParentCategory);
        }
        return c.Type == CategoryType.Income || c.Type == CategoryType.Savings;
    }

    private bool IsUnknown(Category c)
    {
        return (c.Type == CategoryType.None || c.Name == "Unknown") &&
            (c.ParentCategory == null || this.IsUnknown(c.ParentCategory));
    }

    private bool IsInvestment(Category c)
    {
        if (c.Type == CategoryType.None && c.ParentCategory != null)
        {
            return this.IsInvestment(c.ParentCategory);
        }
        return c.Type == CategoryType.Investments;
    }

    private static string GetCategoryCaption(Category c) => c.Name;

    private void GenerateGroup(ReportWriter writer, CashFlowColumns columnTotals, string groupName, Func<Category, bool> inGroup)
    {
        List<Category> rootCategories = this.byCategory.Keys.Where(inGroup).ToList();
        rootCategories.Sort((a, b) => string.Compare(GetCategoryCaption(a), GetCategoryCaption(b)));

        writer.StartExpandableRowGroup();

        CashFlowColumns groupTotals = new CashFlowColumns();
        foreach (Category c in rootCategories)
        {
            CashFlowColumns cc = this.byCategory[c];
            foreach (string columnName in this.columns)
            {
                decimal amount = cc.GetValue(columnName);
                columnTotals.AddValue(columnName, null, amount);
                groupTotals.AddValue(columnName, null, amount);
            }
        }

        WriteRow(writer, true, false, groupName, FormatValues(groupTotals.GetOrderedValues(this.columns)));

        foreach (Category c in rootCategories)
        {
            CashFlowColumns cc = this.byCategory[c];
            this.WriteRow(writer, c, this.columns.Select(name => (name, cc.GetCell(name))).ToList());
        }

        writer.EndExpandableRowGroup();
    }

    private static List<string> FormatValues(IEnumerable<decimal> values) => values.Select(d => d.ToString("N0")).ToList();

    private void GenerateColumn(string columnName, IList<Transaction> transactions, DateTime startDate, DateTime endDate)
    {
        foreach (Transaction t in transactions)
        {
            if (t.Status == TransactionStatus.Void || t.IsDeleted || t.Transfer != null || t.Account == null || t.Account.Type == AccountType.Asset)
            {
                continue;
            }

            if (t.TaxDate < startDate || t.TaxDate >= endDate)
            {
                continue;
            }

            if (t.IsSplit)
            {
                foreach (Split s in t.Splits)
                {
                    if (s.Transfer == null)
                    {
                        if (s.Category != null)
                        {
                            this.TallyCategory(t, s.Category.Root, new Transaction(t, s), columnName, s.Amount);
                        }
                        else if (s.Amount != 0)
                        {
                            this.TallyCategory(t, this.Money.Categories.Unknown, new Transaction(t, s), columnName, s.Amount);
                        }
                    }
                }
                if (t.Splits.Unassigned != 0)
                {
                    this.TallyCategory(t, this.Money.Categories.UnassignedSplit, t, columnName, t.Splits.Unassigned);
                }
            }
            else if (t.Category != null)
            {
                this.TallyCategory(t, t.Category, t, columnName, t.AmountMinusTax);
            }
            else if (t.Amount != 0)
            {
                this.TallyCategory(t, this.Money.Categories.Unknown, t, columnName, t.AmountMinusTax);
            }
        }
    }

    private static void WriteRow(ReportWriter writer, bool header, bool addExpanderCell, string name, IEnumerable<string> values)
    {
        if (header)
        {
            writer.StartHeaderRow();
        }
        else
        {
            writer.StartRow();
        }

        if (addExpanderCell)
        {
            writer.StartCell();
            writer.EndCell();
        }

        writer.StartCell();
        writer.WriteParagraph(name);
        writer.EndCell();

        foreach (string v in values)
        {
            writer.StartCell();
            if (!string.IsNullOrEmpty(v))
            {
                writer.WriteNumber(v);
            }
            writer.EndCell();
        }

        if (header)
        {
            writer.EndHeaderRow();
        }
        else
        {
            writer.EndRow();
        }
    }

    /// <summary>A category's row: each amount links to the transactions (or splits) behind it.</summary>
    private void WriteRow(ReportWriter writer, Category category, List<(string Column, CashFlowCell Cell)> cells)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteParagraph(GetCategoryCaption(category));
        writer.EndCell();

        foreach ((string column, CashFlowCell cell) in cells)
        {
            writer.StartCell();
            if (cell.Data.Count > 0)
            {
                List<Transaction> data = cell.Data;
                string caption = GetCategoryCaption(category) + " " + column;
                writer.WriteElement(MakeNumberLink(cell.Value.ToString("N0"), () => this.NavigateTo(new TransactionList(caption, data))));
            }
            writer.EndCell();
        }

        writer.EndRow();
    }

    /// <summary>A right aligned number that runs <paramref name="click"/> (ReportWriter's links are left aligned).</summary>
    private static TextBlock MakeNumberLink(string text, Action click)
    {
        TextBlock link = new TextBlock
        {
            Text = text,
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
                click();
            }
        };
        return link;
    }

    /// <summary>An amount and the transactions (or splits) that add up to it.</summary>
    private sealed class CashFlowCell
    {
        public List<Transaction> Data { get; } = [];

        public decimal Value { get; set; }
    }

    /// <summary>A row's cells by column name.</summary>
    private sealed class CashFlowColumns
    {
        private readonly Dictionary<string, CashFlowCell> columns = [];

        public void AddValue(string key, Transaction? data, decimal amount)
        {
            if (!this.columns.TryGetValue(key, out CashFlowCell? cell))
            {
                cell = new CashFlowCell();
                this.columns[key] = cell;
            }
            cell.Value += amount;
            if (data != null)
            {
                cell.Data.Add(data);
            }
        }

        public CashFlowCell GetCell(string key) => this.columns.TryGetValue(key, out CashFlowCell? cell) ? cell : new CashFlowCell();

        public decimal GetValue(string key) => this.columns.TryGetValue(key, out CashFlowCell? cell) ? cell.Value : 0;

        public List<decimal> GetOrderedValues(IEnumerable<string> columnKeys) => columnKeys.Select(this.GetValue).ToList();
    }
}
