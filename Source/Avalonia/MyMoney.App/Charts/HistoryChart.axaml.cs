using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Walkabout.Utilities;

namespace MyMoney.App.Charts;

/// <summary>The length of a History column.</summary>
public enum HistoryRange
{
    Year,
    Month,
    Day,
}

/// <summary>One amount on a date (a transaction) that the History chart adds up.</summary>
public sealed class HistoryDataValue
{
    public DateTime Date { get; set; }
    public decimal Value { get; set; }
    public object? UserData { get; set; }
}

/// <summary>A History column: the amounts from <see cref="StartDate"/> to <see cref="EndDate"/>. The selection is one too.</summary>
public sealed class HistoryChartColumn
{
    /// <summary>The amounts, sorted by date.</summary>
    public IReadOnlyList<HistoryDataValue> Values { get; set; } = [];

    public HistoryRange Range { get; set; }

    /// <summary>The color of the bars (the category's or payee's); null draws the default.</summary>
    public Color? Color { get; set; }

    public decimal Amount { get; set; }

    public string Label { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }

    /// <summary>The day after the column (start plus a year, month or day).</summary>
    public DateTime EndDate => this.Range switch
    {
        HistoryRange.Year => this.StartDate.AddYears(1),
        HistoryRange.Month => this.StartDate.AddMonths(1),
        _ => this.StartDate.AddDays(1),
    };

    /// <summary>The date of the first amount (today when there is none).</summary>
    public DateTime ActualStartDate => this.Values.Count > 0 ? this.Values[0].Date : DateTime.Today;
}

/// <summary>
/// The History tab, ported from the WPF HistoryBarChart: the rows shown added up by year (the fiscal year), month or day,
/// up to 24 years, 24 months or 31 days ending with the selection. Clicking a column raises <see cref="SelectionChanged"/>
/// (the main window then shows only that period's rows, which makes it the selection, ready to be split by month or day).
/// </summary>
public partial class HistoryChart : UserControl
{
    private static readonly Color DefaultColor = Colors.DarkSlateBlue;
    private readonly List<HistoryChartColumn> columns = [];
    private HistoryChartColumn? selection;
    private int fiscalYearStart;
    private bool updating;

    public HistoryChart()
    {
        this.InitializeComponent();
        this.HistoryRangeCombo.ItemsSource = Enum.GetValues<HistoryRange>();
        this.HistoryRangeCombo.SelectedIndex = 0;
        this.HistoryRangeCombo.SelectionChanged += this.OnRangeChanged;
        this.Chart.ToolTipGenerator = v => $"{v.Label}\n{v.Value.ToString("C0", CultureInfo.CurrentCulture)}";
        this.Chart.ValueClicked += this.OnColumnClicked;
    }

    /// <summary>Raised when a column is clicked: <see cref="Selection"/> is then that column.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>The bar chart the columns are drawn in.</summary>
    public BarChart BarChart => this.Chart;

    /// <summary>The columns drawn, oldest first.</summary>
    public IReadOnlyList<HistoryChartColumn> Columns => this.columns;

    /// <summary>What is drawn: its amounts, by its range, ending with its end. Setting it draws the chart again.</summary>
    public HistoryChartColumn? Selection
    {
        get => this.selection;
        set
        {
            this.selection = value;
            this.UpdateChart();
        }
    }

    /// <summary>The month (0 = January) the fiscal year starts with; years are labelled FYnn when it isn't January.</summary>
    public int FiscalYearStart
    {
        get => this.fiscalYearStart;
        set
        {
            if (this.fiscalYearStart != value)
            {
                this.fiscalYearStart = value;
                this.UpdateChart();
            }
        }
    }

    private void OnColumnClicked(object? sender, ChartDataValue value)
    {
        if (value.UserData is HistoryChartColumn column)
        {
            this.selection = column;
            this.SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnRangeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.updating)
        {
            return;
        }
        if (this.selection != null && this.HistoryRangeCombo.SelectedItem is HistoryRange range)
        {
            this.selection.Range = range;
        }
        this.UpdateChart();
    }

    /// <summary>Adds the selection's amounts up into columns and draws them.</summary>
    public void UpdateChart()
    {
        if (this.updating)
        {
            return;
        }
        this.updating = true;
        try
        {
            this.columns.Clear();
            HistoryChartColumn? selected = this.selection;
            if (selected == null || selected.Values.Count == 0)
            {
                this.Chart.Data = null;
                return;
            }
            this.HistoryRangeCombo.SelectedItem = selected.Range;
            HistoryRange range = selected.Range;
            Color color = selected.Color ?? DefaultColor;

            int maxColumns;
            DateTime startDate;
            DateTime endDate;
            if (range == HistoryRange.Month)
            {
                maxColumns = 24;
                startDate = selected.EndDate.AddMonths(-maxColumns);
                endDate = startDate.AddMonths(1);
            }
            else if (range == HistoryRange.Day)
            {
                maxColumns = 31;
                startDate = selected.EndDate.AddDays(-maxColumns);
                endDate = startDate.AddDays(1);
            }
            else
            {
                maxColumns = 24;
                DateTime yearStart = new DateTime(selected.EndDate.Year, this.fiscalYearStart + 1, 1);
                if (yearStart > selected.EndDate)
                {
                    yearStart = yearStart.AddYears(-1);
                }
                startDate = yearStart.AddYears(-maxColumns);
                endDate = startDate.AddYears(1);
            }

            bool started = false;
            decimal total = 0;
            List<HistoryDataValue> bucket = [];
            foreach (HistoryDataValue t in selected.Values)
            {
                if (t.Date < startDate)
                {
                    continue;
                }
                // a while loop: the columns before the data starts are skipped, the empty ones after are added
                while (t.Date >= endDate)
                {
                    if (bucket.Count > 0 || started)
                    {
                        started = true;
                        this.AddColumn(startDate, range, total, bucket, color);
                    }
                    startDate = endDate;
                    endDate = range switch
                    {
                        HistoryRange.Year => endDate.AddYears(1),
                        HistoryRange.Month => endDate.AddMonths(1),
                        _ => endDate.AddDays(1),
                    };
                    total = 0;
                    bucket = [];
                }
                total += t.Value;
                bucket.Add(t);
            }
            if (bucket.Count > 0 || started)
            {
                this.AddColumn(startDate, range, total, bucket, color);
            }
            if (this.columns.Count > maxColumns)
            {
                this.columns.RemoveRange(0, this.columns.Count - maxColumns);
            }

            // mostly negative (expenses): drawn as positive amounts
            int count = this.columns.Count(c => c.Amount != 0);
            int negatives = this.columns.Count(c => c.Amount < 0);
            if (negatives > count / 2)
            {
                foreach (HistoryChartColumn c in this.columns)
                {
                    c.Amount = -c.Amount;
                }
            }

            if (color == Colors.Transparent || color == Colors.White)
            {
                color = Colors.Gray; // no color on the category
            }
            ChartData data = new ChartData();
            ChartDataSeries series = new ChartDataSeries("History");
            foreach (HistoryChartColumn column in this.columns)
            {
                series.Add(new ChartDataValue(column.Label, (double)column.Amount, column) { Color = color });
            }
            data.AddSeries(series);
            this.Chart.Data = data;
            this.Chart.Refresh();
        }
        finally
        {
            this.updating = false;
        }
    }

    private void AddColumn(DateTime start, HistoryRange range, decimal total, List<HistoryDataValue> bucket, Color color)
    {
        string label = range switch
        {
            HistoryRange.Year => this.fiscalYearStart > 0 ? "FY" + (start.Year + 1).ToString(CultureInfo.InvariantCulture)
                : start.Year.ToString(CultureInfo.InvariantCulture),
            HistoryRange.Month => $"{start.Month:00}/{start.Year % 100:00}",
            _ => $"{start.Day:00}",
        };
        this.columns.Add(new HistoryChartColumn { Amount = total, Range = range, Label = label, Values = bucket, Color = color, StartDate = start });
    }

    /// <summary>Export…: the columns as a temporary CSV file, which then opens (as in WPF).</summary>
    private void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (this.Chart.Data is { Series.Count: > 0 } data)
        {
            string name = Path.Combine(Path.GetTempPath(), $"MyMoney-history-{Guid.NewGuid():N}.csv");
            File.WriteAllText(name, data.ToCsv());
            InternetExplorer.OpenUrl(IntPtr.Zero, name);
        }
    }
}
