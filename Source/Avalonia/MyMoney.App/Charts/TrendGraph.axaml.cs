using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Utilities;
using Walkabout.Views.Controls;

namespace MyMoney.App.Charts;

/// <summary>
/// The Trends tab (and the Stock tab): a balance over time, ported from the WPF TrendGraph. Shows the range from
/// <see cref="Start"/> to <see cref="End"/> (a year back from today at first), and earlier ranges of the same length as more
/// series ("Add series"), all drawn from day one of their range so they overlay. The mouse wheel zooms (with Ctrl it pans).
/// </summary>
public partial class TrendGraph : UserControl
{
    // WPF's AreaChartColor1-8 (Themes/Light.xaml and Dark.xaml)
    private static readonly Color[] LightColors =
    [
        Colors.SkyBlue, Colors.Pink, Color.Parse("#E8E395"), Colors.LightSalmon,
        Colors.DarkSeaGreen, Colors.Silver, Colors.PaleGreen, Colors.Wheat,
    ];
    private static readonly Color[] DarkColors =
    [
        Color.Parse("#565CAF"), Color.Parse("#7D3787"), Color.Parse("#63622E"), Color.Parse("#603628"),
        Color.Parse("#2D5E33"), Color.Parse("#505B55"), Color.Parse("#185944"), Color.Parse("#6B4841"),
    ];

    // WPF's mouse wheel steps: one notch is a month, two half a year, three or more a year
    private static readonly CalendarRange[] WheelSteps = [0, CalendarRange.Monthly, CalendarRange.SemiAnnually, CalendarRange.Annually];

    private readonly Random random = new Random();
    private IGraphGenerator? generator;
    private List<TrendValue> data = [];
    private CalendarRange range = CalendarRange.Annually;
    private int years = 1;
    private bool yearToDate;
    private bool showAll;
    private int series = 1;

    public TrendGraph()
    {
        this.InitializeComponent();
        this.End = DateTime.Today;
        this.Start = Step(this.End, this.range, this.years, -1);
        this.Chart.ToolTipGenerator = v => $"{v.Label}\n{v.Value.ToString("C0", CultureInfo.CurrentCulture)}";
        this.Chart.ValueClicked += (_, v) =>
        {
            if (v.UserData is Transaction t)
            {
                this.TransactionClicked?.Invoke(t);
            }
        };
        this.PointerWheelChanged += this.OnWheel;
        this.KeyDown += this.OnKeyDown;
        this.Focusable = true;
        this.TrendMenu.Opening += (_, _) => this.UpdateMenu();
    }

    /// <summary>Raised when a point that stands for a transaction is clicked (the main window selects it, as in WPF).</summary>
    public event Action<Transaction>? TransactionClicked;

    /// <summary>The first day shown (of the newest series).</summary>
    public DateTime Start { get; private set; }

    /// <summary>The last day shown.</summary>
    public DateTime End { get; private set; }

    /// <summary>The chart the values are drawn in.</summary>
    public AreaChart AreaChart => this.Chart;

    /// <summary>What is drawn: null draws nothing. Setting it draws the graph again.</summary>
    public IGraphGenerator? Generator
    {
        get => this.generator;
        set
        {
            this.generator = value;
            this.GenerateGraph();
        }
    }

    /// <summary>The series of the range shown, the one that is drawn in front.</summary>
    public ChartDataSeries? SelectedSeries { get; private set; }

    /// <summary>Draws the graph again from the generator.</summary>
    public void GenerateGraph()
    {
        ChartData chartData = new ChartData();
        this.SelectedSeries = null;
        if (this.generator != null)
        {
            this.data = this.generator.Generate().ToList();
            if (this.data.Count > 0)
            {
                if (this.yearToDate)
                {
                    this.End = DateTime.Today;
                    this.Start = Step(this.End, CalendarRange.Annually, 1, -1);
                }
                else if (this.showAll)
                {
                    this.Start = DateTime.Today;
                    this.End = DateTime.Today;
                    foreach (TrendValue d in this.data.Where(d => d.Date.Year >= 1900))
                    {
                        this.Start = d.Date < this.Start ? d.Date : this.Start;
                        this.End = d.Date > this.End ? d.Date : this.End;
                    }
                }

                int days = (this.End - this.Start).Days;
                if (this.series > 1)
                {
                    DateTime previous = this.Start.AddDays(-days * (this.series - 1));
                    for (int i = 1; i < this.series; i++)
                    {
                        DateTime next = previous.AddDays(days);
                        this.AddSeries(chartData, previous, next, this.GetColor(i));
                        previous = next;
                    }
                }
                this.SelectedSeries = this.AddSeries(chartData, this.Start, this.End, this.GetColor(0));
            }
        }
        else
        {
            this.data = [];
        }
        this.Chart.Data = chartData;
        this.Chart.SelectedSeries = this.SelectedSeries;
        this.Chart.Refresh();
    }

    /// <summary>One value per day from <paramref name="start"/> to <paramref name="end"/>: the last one on or before that day.</summary>
    private ChartDataSeries AddSeries(ChartData chartData, DateTime start, DateTime end, Color color)
    {
        string name = (end - start).Days > 360 ? start.Year.ToString(CultureInfo.CurrentCulture) : start.ToShortDateString();
        ChartDataSeries s = new ChartDataSeries(name) { Color = color, Flipped = this.generator!.IsFlipped };
        chartData.AddSeries(s);

        DateTime last = start;
        TrendValue lastValue = new TrendValue();
        foreach (TrendValue v in this.data)
        {
            // the values are sorted by date
            if (v.Date > end)
            {
                break;
            }
            if (v.Date >= start)
            {
                // values on the same day add up: the day shows the last
                if (last != v.Date)
                {
                    AddDays(s, lastValue, last, v.Date);
                }
                last = v.Date;
            }
            lastValue = v;
        }
        AddDays(s, lastValue, last, end.AddDays(1));
        return s;
    }

    /// <summary>Repeats <paramref name="v"/> for each day from <paramref name="start"/> up to <paramref name="end"/>, so the graph spans the range.</summary>
    private static void AddDays(ChartDataSeries s, TrendValue v, DateTime start, DateTime end)
    {
        string label = v.Date.ToShortDateString();
        for (DateTime day = start.Date; day < end.Date; day = day.AddDays(1))
        {
            s.Add(new ChartDataValue(label, (double)v.Value, v.UserData));
        }
    }

    private Color GetColor(int index)
    {
        Color[] palette = Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? DarkColors : LightColors;
        return index < palette.Length
            ? palette[index]
            : Color.FromRgb((byte)this.random.Next(0, 255), (byte)this.random.Next(0, 255), (byte)this.random.Next(0, 255));
    }

    private static DateTime Step(DateTime start, CalendarRange range, int years, int direction) => range switch
    {
        CalendarRange.Annually => start.AddYears(years * direction),
        CalendarRange.BiMonthly => start.AddMonths(2 * direction),
        CalendarRange.Daily => start.AddDays(direction),
        CalendarRange.Monthly => start.AddMonths(direction),
        CalendarRange.Quarterly => start.AddMonths(4 * direction),
        CalendarRange.SemiAnnually => start.AddMonths(6 * direction),
        CalendarRange.TriMonthly => start.AddMonths(3 * direction),
        CalendarRange.Weekly => start.AddDays(7 * direction),
        CalendarRange.BiWeekly => start.AddDays(14 * direction),
        _ => start,
    };

    /// <summary>Keeps the range from going past today (moving it back whole).</summary>
    private void Pin()
    {
        if (this.End > DateTime.Today)
        {
            TimeSpan span = this.End - this.Start;
            this.End = DateTime.Today;
            this.Start = this.End - span;
        }
    }

    private void UpdateMenu()
    {
        this.TrendYearToDateItem.IsChecked = this.yearToDate;
        this.TrendShowAllItem.IsChecked = this.showAll;
        this.TrendZoomInItem.IsEnabled = this.range > CalendarRange.Daily;
        this.TrendRemoveSeriesItem.IsEnabled = this.series > 1;
        this.TrendExportItem.IsEnabled = this.Chart.Data?.Series.Count > 0;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        int notches = (int)Math.Round(e.Delta.Y);
        if (notches == 0)
        {
            return;
        }
        int direction = notches < 0 ? -1 : 1;
        CalendarRange step = WheelSteps[Math.Min(Math.Abs(notches), WheelSteps.Length - 1)];
        this.Start = Step(this.Start, step, 1, direction);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            this.End = Step(this.End, step, 1, direction); // pan
        }
        this.yearToDate = false;
        this.showAll = false;
        this.Pin();
        this.GenerateGraph();
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.F2:
                this.Next();
                break;
            case Key.F1:
                this.Previous();
                break;
            case Key.Add or Key.OemPlus:
                this.ZoomIn();
                break;
            case Key.Subtract or Key.OemMinus:
                this.ZoomOut();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnYearToDateClick(object? sender, RoutedEventArgs e)
    {
        this.yearToDate = !this.yearToDate;
        this.showAll = false;
        this.GenerateGraph();
    }

    private void OnShowAllClick(object? sender, RoutedEventArgs e)
    {
        this.yearToDate = false;
        this.showAll = true;
        this.GenerateGraph();
    }

    private void OnNextClick(object? sender, RoutedEventArgs e) => this.Next();

    private void OnPreviousClick(object? sender, RoutedEventArgs e) => this.Previous();

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => this.ZoomIn();

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => this.ZoomOut();

    /// <summary>The next range of the same length (Ctrl+F2).</summary>
    public void Next()
    {
        if (this.range == CalendarRange.Annually)
        {
            this.Start = Step(this.Start, this.range, 1, 1);
            this.End = Step(this.End, this.range, 1, 1);
        }
        else
        {
            this.Start = this.End;
            this.End = Step(this.Start, this.range, 1, 1);
        }
        // WPF left Year to date on, which put the range straight back
        this.yearToDate = false;
        this.showAll = false;
        this.Pin();
        this.GenerateGraph();
    }

    /// <summary>The previous range of the same length (Ctrl+F1).</summary>
    public void Previous()
    {
        if (this.range == CalendarRange.Annually)
        {
            this.Start = Step(this.Start, this.range, 1, -1);
            this.End = Step(this.End, this.range, 1, -1);
        }
        else
        {
            this.End = this.Start;
            this.Start = Step(this.Start, this.range, 1, -1);
        }
        this.yearToDate = false;
        this.showAll = false;
        this.GenerateGraph();
    }

    /// <summary>A shorter range: one year less, then a shorter period, down to a day.</summary>
    public void ZoomIn()
    {
        if (this.range <= CalendarRange.Daily)
        {
            return;
        }
        if (this.years > 1)
        {
            this.years--;
        }
        else
        {
            this.range--;
        }
        this.End = Step(this.Start, this.range, this.years, 1);
        this.yearToDate = false;
        this.showAll = false;
        this.Pin();
        this.GenerateGraph();
    }

    /// <summary>A longer range: a longer period, then one more year at a time.</summary>
    public void ZoomOut()
    {
        if (this.range == CalendarRange.Annually)
        {
            this.years++;
        }
        else
        {
            this.range++;
        }
        this.End = Step(this.Start, this.range, this.years, 1);
        this.yearToDate = false;
        this.showAll = false;
        this.Pin();
        this.GenerateGraph();
    }

    private async void OnSetRangeClick(object? sender, RoutedEventArgs e)
    {
        if (await DateRangeDialog.PickAsync("Graph Range", this.Start, this.End) is (DateTime start, DateTime end))
        {
            this.Start = start;
            this.End = end;
            this.yearToDate = false;
            this.showAll = false;
            this.GenerateGraph();
        }
    }

    private void OnAddSeriesClick(object? sender, RoutedEventArgs e)
    {
        this.series++;
        this.GenerateGraph();
    }

    private void OnRemoveSeriesClick(object? sender, RoutedEventArgs e)
    {
        if (this.series > 1)
        {
            this.series--;
            this.GenerateGraph();
        }
    }

    /// <summary>Export…: the values as a temporary CSV file, which then opens (as in WPF).</summary>
    private void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (this.Chart.Data is { Series.Count: > 0 } chartData)
        {
            string name = Path.Combine(Path.GetTempPath(), $"MyMoney-trends-{Guid.NewGuid():N}.csv");
            File.WriteAllText(name, chartData.ToCsv());
            InternetExplorer.OpenUrl(IntPtr.Zero, name);
        }
    }
}
