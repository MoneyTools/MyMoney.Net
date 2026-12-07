using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.Utilities;

namespace MyMoney.App.Charts;

/// <summary>A pie slice: the amounts of a category (and its subcategories) in the rows.</summary>
public sealed class CategoryData(Category category)
{
    public Category Category { get; } = category;

    public string Name => this.Category.Name;

    public double Total { get; set; }

    /// <summary>
    /// The category's own color, else one made from its name (WPF's CategoryData.GetColorFromCategoryName: black for
    /// Unknown and the deleted-account transfers).
    /// </summary>
    public Color Color => !string.IsNullOrWhiteSpace(this.Category.Color) && this.Category.Color.StartsWith('#') ? NamedColors.Get(this.Category.Color)
        : this.Name is "Unknown" or "Xfer from Deleted Account" or "Xfer to Deleted Account" ? Colors.Black
        : NamedColors.Get(this.Name);
}

/// <summary>
/// The Incomes and Expenses tabs, ported from the WPF CategoryChart: the rows' amounts by top category (or, under
/// <see cref="CategoryFilter"/>, by its subcategories) as a pie, with a legend and the total. Clicking a slice or a
/// legend name raises <see cref="SelectionChanged"/> (the main window then shows only that category's rows).
/// Unlike WPF, drawing the chart doesn't store a made-up color in categories that have none (that marked the file edited).
/// </summary>
public partial class CategoryChart : UserControl
{
    private readonly Category unassigned = new Category { Name = "Unassigned", Type = CategoryType.None };
    private IList<Transaction>? transactions;
    private ChartDataSeries series = new ChartDataSeries();

    public CategoryChart()
    {
        this.InitializeComponent();
        this.Pie.ToolTipGenerator = v => $"{v.Label}\n{v.Value.ToString("C0", CultureInfo.CurrentCulture)}";
        this.Pie.ValueClicked += (_, v) =>
        {
            if (v.UserData is CategoryData data)
            {
                this.Select(data);
            }
        };
    }

    /// <summary>Raised when a slice or a legend name is clicked: <see cref="Selection"/> is then its category.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Which categories this chart adds up: Income (incomes and savings) or Expense.</summary>
    public CategoryType CategoryType { get; set; } = CategoryType.Expense;

    /// <summary>Only this category's subcategories are shown (each with its own subcategories); null shows the top categories.</summary>
    public Category? CategoryFilter { get; set; }

    /// <summary>The file's Unknown category: rows without a category match it as a filter.</summary>
    public Category? Unknown { get; set; }

    /// <summary>The slice last clicked.</summary>
    public CategoryData? Selection { get; private set; }

    /// <summary>The pie.</summary>
    public PieChart PieChart => this.Pie;

    /// <summary>The slices, largest first (hidden ones too).</summary>
    public IReadOnlyList<ChartDataValue> Slices => this.series.Values.ToList();

    /// <summary>The total of the slices shown.</summary>
    public decimal Total { get; private set; }

    /// <summary>The rows to add up. Setting them draws the chart again.</summary>
    public IList<Transaction>? Transactions
    {
        get => this.transactions;
        set
        {
            this.transactions = value;
            this.UpdateChart();
        }
    }

    /// <summary>Leaves the slice named <paramref name="name"/> out (or puts it back), as the legend's check box does.</summary>
    public void SetHidden(string name, bool hidden)
    {
        ChartDataValue value = this.series.Values.Single(v => v.Label == name);
        value.Hidden = hidden;
        this.ShowTotals();
    }

    private void Select(CategoryData data)
    {
        this.Selection = data;
        this.SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool MatchesFilter(Category? c) => this.CategoryFilter == null || (c != null && this.CategoryFilter.Contains(c)) || (this.CategoryFilter == this.Unknown && c == null);

    private void UpdateChart()
    {
        Dictionary<Category, CategoryData> map = [];
        foreach (Transaction t in this.transactions ?? [])
        {
            decimal amount = t.Amount;
            if (t.IsSplit)
            {
                foreach (Split s in t.Splits.GetSplits())
                {
                    // transfers are in neither chart
                    if (s.Transfer == null && this.MatchesFilter(s.Category))
                    {
                        this.Tally(map, s.Category, s.Amount);
                    }
                    amount -= s.Amount;
                }
                if (amount != 0)
                {
                    this.Tally(map, null, amount);
                }
            }
            else if (t.Transfer == null && this.MatchesFilter(t.Category))
            {
                this.Tally(map, t.Category, amount);
            }
        }

        this.series = new ChartDataSeries(this.CategoryType.ToString());
        foreach (CategoryData item in map.Values.OrderByDescending(c => Math.Abs(c.Total)))
        {
            this.series.Add(new ChartDataValue(item.Name, item.Total, item) { Color = item.Color });
        }
        ChartData data = new ChartData();
        data.AddSeries(this.series);
        this.Pie.Data = data;
        this.ShowTotals();
    }

    /// <summary>Adds <paramref name="amount"/> to the slice of <paramref name="c"/> (rolled up to a top category, or to a child of the filter).</summary>
    private void Tally(Dictionary<Category, CategoryData> map, Category? c, decimal amount)
    {
        if (c == null)
        {
            c = this.unassigned; // in both charts, as in WPF
        }
        else if (this.CategoryType == CategoryType.Income ? c.Type is not (CategoryType.Income or CategoryType.Savings) : c.Type != CategoryType.Expense)
        {
            return;
        }

        if (this.CategoryFilter == null)
        {
            c = c.Root;
        }
        else
        {
            // a grandchild of the filter counts in its child
            while (c != null && c != this.CategoryFilter && c.ParentCategory != this.CategoryFilter)
            {
                c = c.ParentCategory;
            }
            if (c == null)
            {
                return;
            }
        }
        if (!map.TryGetValue(c, out CategoryData? data))
        {
            map[c] = data = new CategoryData(c);
        }
        data.Total += (double)amount;
    }

    /// <summary>Redraws the pie, the legend and the total of the slices shown.</summary>
    private void ShowTotals()
    {
        this.Total = (decimal)this.series.Values.Where(v => !v.Hidden).Sum(v => v.Value);
        this.TotalText.Text = this.Total.ToString("C2", CultureInfo.CurrentCulture);
        this.Pie.Refresh();
        this.LegendPanel.Children.Clear();
        foreach (ChartDataValue value in this.series.Values)
        {
            CategoryData data = (CategoryData)value.UserData!;
            CheckBox shown = new CheckBox { IsChecked = !value.Hidden, MinWidth = 0, Padding = new Avalonia.Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(shown, "Include in the chart");
            shown.IsCheckedChanged += (_, _) => this.SetHidden(value.Label, shown.IsChecked != true);
            Border swatch = new Border
            {
                Width = 12, Height = 12, Margin = new Avalonia.Thickness(4, 0),
                Background = new SolidColorBrush(value.Color ?? Colors.Gray),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Button name = new Button
            {
                Content = value.Label, Padding = new Avalonia.Thickness(2, 0), Background = Brushes.Transparent, BorderThickness = new Avalonia.Thickness(0),
                VerticalAlignment = VerticalAlignment.Center, Tag = value,
            };
            ToolTip.SetTip(name, "Show these transactions");
            name.Click += (_, _) => this.Select(data);
            TextBlock amount = new TextBlock
            {
                Text = value.Value.ToString("C2", CultureInfo.CurrentCulture), VerticalAlignment = VerticalAlignment.Center,
                Opacity = value.Hidden ? 0.5 : 1,
            };
            DockPanel row = new DockPanel { Tag = value };
            DockPanel.SetDock(amount, Dock.Right);
            row.Children.Add(amount);
            row.Children.Add(shown);
            row.Children.Add(swatch);
            row.Children.Add(name);
            this.LegendPanel.Children.Add(row);
        }
    }

    /// <summary>Export…: the slices as a temporary CSV file, which then opens (as in WPF).</summary>
    private void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (this.series.Values.Count > 0)
        {
            ChartData data = new ChartData();
            ChartDataSeries copy = new ChartDataSeries("Categories");
            foreach (ChartDataValue v in this.series.Values)
            {
                copy.Add(new ChartDataValue(v.Label, v.Value));
            }
            data.AddSeries(copy);
            string name = Path.Combine(Path.GetTempPath(), $"MyMoney-categories-{Guid.NewGuid():N}.csv");
            File.WriteAllText(name, data.ToCsv());
            InternetExplorer.OpenUrl(IntPtr.Zero, name);
        }
    }
}
