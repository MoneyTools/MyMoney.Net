using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using MyMoney.App.Charts;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Views;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>The graph area under the transactions (WPF's TabForGraphs): which tabs show, and what they draw.</summary>
public partial class MainWindow
{
    private const double ChartHeight = 220;
    private bool chartsDirty;
    private bool generatingTrendGraph;
    private DownloadLog? downloadLog;
    private Security? stockSecurity;
    private int? chartFiscalYearStart;

    private void InitializeCharts()
    {
        this.Transactions.RowsShown += this.SetChartsDirty;
        this.TransactionGraph.TransactionClicked += t => this.Transactions.SelectRow(t);
        this.SecuritiesPane.SelectedChanged += this.SetChartsDirty;
        this.PieChartIncomes.SelectionChanged += this.OnPieChartSelectionChanged;
        this.PieChartExpenses.SelectionChanged += this.OnPieChartSelectionChanged;
        this.HistoryChart.SelectionChanged += (_, _) =>
        {
            if (this.HistoryChart.Selection is { } column)
            {
                this.Transactions.SetDateRange(column.StartDate, column.EndDate);
            }
        };
    }

    /// <summary>Updates the charts once things settle (WPF's SetChartsDirty): many changes in a row make one update.</summary>
    private void SetChartsDirty()
    {
        if (!this.chartsDirty)
        {
            this.chartsDirty = true;
            Dispatcher.UIThread.Post(this.UpdateCharts, DispatcherPriority.Background);
        }
    }

    private void OnChartTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source == this.ChartTabs)
        {
            this.SetChartsDirty();
        }
    }

    /// <summary>Shows the chart tabs that go with what is shown (as WPF's UpdateCharts), and draws the selected one.</summary>
    private void UpdateCharts()
    {
        this.chartsDirty = false;
        bool transactions = this.money != null && this.Transactions.IsVisible && this.Transactions.ViewName != TransactionViewName.None;
        Security? security = this.money == null ? null
            : this.SecuritiesPane.IsVisible ? this.SecuritiesPane.Selected
            : transactions ? this.Transactions.Subject as Security
            : null;
        bool securities = this.money != null && this.SecuritiesPane.IsVisible;

        bool history = transactions && (this.Transactions.Account != null || this.Transactions.Subject is Category or Payee);
        bool historyWasHidden = !this.TabHistory.IsVisible;
        this.TabTrends.IsVisible = transactions;
        this.TabHistory.IsVisible = history;
        this.TabIncomes.IsVisible = transactions;
        this.TabExpenses.IsVisible = transactions;
        this.TabStock.IsVisible = security != null || securities;
        this.ShowChartArea(this.TabTrends.IsVisible || this.TabStock.IsVisible);
        if (history && historyWasHidden && this.Transactions.Subject is Category or Payee)
        {
            this.ChartTabs.SelectedItem = this.TabHistory; // as WPF, for a category or payee
        }
        if (!transactions)
        {
            this.TransactionGraph.Generator = null;
        }
        if (this.ChartTabs.SelectedItem is not TabItem { IsVisible: true })
        {
            this.ChartTabs.SelectedItem = this.ChartTabs.Items.OfType<TabItem>().FirstOrDefault(t => t.IsVisible);
        }
        else if (securities && this.ChartTabs.SelectedItem != this.TabStock)
        {
            this.ChartTabs.SelectedItem = this.TabStock; // WPF selects it for the securities view
        }

        if (transactions && this.ChartTabs.SelectedItem == this.TabTrends)
        {
            this.UpdateTransactionGraph();
        }
        if (history && this.ChartTabs.SelectedItem == this.TabHistory)
        {
            this.UpdateHistoryChart();
        }
        if (transactions && this.ChartTabs.SelectedItem == this.TabIncomes)
        {
            this.UpdatePieChart(this.PieChartIncomes);
        }
        if (transactions && this.ChartTabs.SelectedItem == this.TabExpenses)
        {
            this.UpdatePieChart(this.PieChartExpenses);
        }
        this.UpdateStockGraph(security);
    }

    /// <summary>
    /// The History chart (WPF's UpdateHistoryChart): the rows shown but transfers, added up by year, month or day, in the
    /// category's color (or the payee's). After a column is picked the rows are that period's, and the column stays the
    /// selection so its months or days can be shown.
    /// </summary>
    private void UpdateHistoryChart()
    {
        this.chartFiscalYearStart ??= this.FiscalYearStart;
        this.HistoryChart.FiscalYearStart = this.chartFiscalYearStart.Value;

        Category? category = this.Transactions.Subject as Category;
        Payee? payee = this.Transactions.Subject as Payee;
        Avalonia.Media.Color? color = !string.IsNullOrEmpty(category?.InheritedColor) ? NamedColors.Get(category.InheritedColor)
            : payee != null ? NamedColors.Get(payee.Name)
            : null;

        TransactionViewName viewName = this.Transactions.ViewName;
        List<HistoryDataValue> rows = [];
        foreach (Transaction t in this.Transactions.ShownRows)
        {
            if (t.Transfer != null)
            {
                continue;
            }
            decimal amount = viewName switch
            {
                TransactionViewName.ByCategory or TransactionViewName.ByCategoryCustom => t.CurrencyNormalizedAmount(t.AmountMinusTax),
                TransactionViewName.ByPayee => t.CurrencyNormalizedAmount(t.Amount),
                _ => t.Amount,
            };
            if (t.Investment != null)
            {
                // an added or removed holding counts at its value
                if (t.InvestmentType == InvestmentType.Add)
                {
                    amount += t.Investment.UnitPrice * t.Investment.Units;
                }
                else if (t.InvestmentType == InvestmentType.Remove)
                {
                    amount -= t.Investment.UnitPrice * t.Investment.Units;
                }
            }
            rows.Add(new HistoryDataValue { Date = t.Date, UserData = t, Value = amount });
        }

        // the picked column while its period is shown; otherwise everything, by the range last chosen
        HistoryChartColumn? selection = this.Transactions.DateRange != null ? this.HistoryChart.Selection : null;
        selection ??= new HistoryChartColumn { Range = this.HistoryChart.Selection?.Range ?? HistoryRange.Year };
        selection.Values = rows;
        selection.Color = color;
        if (selection.StartDate == DateTime.MinValue)
        {
            selection.StartDate = selection.ActualStartDate;
        }
        this.HistoryChart.Selection = selection;
    }

    /// <summary>
    /// The Incomes or Expenses pie (WPF's UpdateCharts): the rows shown by category; for a subcategory, its parent's rows,
    /// so the pie has something to compare it with. Rows that all share a top category show its subcategories.
    /// </summary>
    private void UpdatePieChart(CategoryChart chart)
    {
        Category? filter = this.Transactions.Subject as Category;
        Category? parent = filter == null ? null : filter.HasSubcategories ? filter : filter.ParentCategory ?? filter;
        IList<Transaction> rows = this.Transactions.ShownRows.ToList();
        if (parent != filter)
        {
            rows = this.money!.Transactions.GetTransactionsByCategory(parent, null);
        }
        parent ??= FindCommonParent(rows);
        chart.CategoryFilter = parent;
        chart.Unknown = this.money!.Categories.FindCategory("Unknown"); // the Unknown getter would create it, marking the file edited
        chart.Transactions = rows;
    }

    /// <summary>The top category every row has (a report's rows, say), else null.</summary>
    private static Category? FindCommonParent(IList<Transaction> rows)
    {
        Category? root = null;
        foreach (Transaction t in rows)
        {
            if (t.Category == null)
            {
                return null;
            }
            if (root == null)
            {
                root = t.Category.Root;
            }
            else if (root != t.Category.Root)
            {
                return null;
            }
        }
        return root;
    }

    private void OnPieChartSelectionChanged(object? sender, EventArgs e)
    {
        if (sender is CategoryChart { Selection: { } data })
        {
            // the Unassigned slice is no category of the file
            this.Transactions.SetCategoryFilter(this.money?.Categories.Contains(data.Category) == true ? data.Category : null, data.Name);
        }
    }

    /// <summary>The Stock graph: the security's price history from the quotes the WPF app downloaded (StockQuotes folder).</summary>
    private async void UpdateStockGraph(Security? security)
    {
        if (security == this.stockSecurity)
        {
            return;
        }
        this.stockSecurity = security;
        this.StockGraph.Generator = null;
        if (security != null && !string.IsNullOrEmpty(security.Symbol) && this.downloadLog != null)
        {
            try
            {
                StockQuoteHistory? history = await this.downloadLog.GetHistory(security.Symbol);
                if (history != null && this.stockSecurity == security)
                {
                    this.StockGraph.Generator = new SecurityGraphGenerator(history, security);
                }
            }
            catch (Exception ex)
            {
                this.ShowMessage($"Could not read the price history of {security.Symbol}: {ex.Message}");
            }
        }
    }

    private void ShowChartArea(bool show)
    {
        if (this.ChartTabs.IsVisible == show)
        {
            return;
        }
        this.ChartTabs.IsVisible = show;
        this.ChartSplitter.IsVisible = show;
        this.ContentGrid.RowDefinitions[2].Height = new GridLength(show ? ChartHeight : 0);
    }

    /// <summary>
    /// The Trends graph: the running balance of the rows shown, or for a brokerage or retirement account its market
    /// value each day (from the downloaded quote history, prepared in the background as in WPF).
    /// </summary>
    private async void UpdateTransactionGraph()
    {
        MoneyData money = this.money!;
        Account? account = this.Transactions.Account;
        if (account is { Type: AccountType.Brokerage or AccountType.Retirement } && this.Transactions.QuoteCache is { } cache)
        {
            if (this.generatingTrendGraph)
            {
                return;
            }
            try
            {
                // one at a time, since a restart is not cheaper than finishing
                this.generatingTrendGraph = true;
                this.TransactionGraph.Generator = null;
                BrokerageAccountGraphGenerator generator = new BrokerageAccountGraphGenerator(money, cache, account);
                await Task.Run(() => generator.Prepare(this));
                if (this.Transactions.Account == account && this.money == money)
                {
                    this.TransactionGraph.Generator = generator;
                }
            }
            catch (Exception ex)
            {
                this.ShowMessage($"Could not draw the trend graph: {ex.Message}");
            }
            finally
            {
                this.generatingTrendGraph = false;
            }
        }
        else
        {
            this.TransactionGraph.Generator = new TransactionGraphGenerator(this.Transactions.ShownRows.ToList(), account,
                this.Transactions.Subject as Category, this.Transactions.ViewName);
        }
    }
}
