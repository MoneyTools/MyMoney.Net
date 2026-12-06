using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MyMoney.App.Charts;

namespace MyMoney.App.Tests;

/// <summary>The custom-drawn bar and area charts: layout, hit testing, clicks, and odd data.</summary>
public class ChartTests
{
    [AvaloniaTest]
    public void BarChartHitTestsTheValueUnderAPoint()
    {
        ChartData data = Data(Series("A", 10, 20, 30));
        BarChart chart = Show(new BarChart { Data = data });

        IReadOnlyList<(ChartDataValue Value, Rect Bounds)> bars = chart.GetBars();
        Assert.That(bars, Has.Count.EqualTo(3));
        foreach ((ChartDataValue value, Rect bounds) in bars)
        {
            Assert.That(chart.HitTestValue(bounds.Center), Is.SameAs(value));
        }
        Assert.That(bars[2].Bounds.Height, Is.EqualTo(bars[0].Bounds.Height * 3).Within(0.5), "heights are proportional");
        Assert.That(chart.HitTestValue(new Point(bars[0].Bounds.Center.X, bars[0].Bounds.Top - 5)), Is.Null, "above the bar");
        Assert.That(chart.HitTestValue(new Point(1, 1)), Is.Null, "outside the plot");
    }

    [AvaloniaTest]
    public void GroupedBarsSitSideBySideAndStackedBarsOnTopOfEachOther()
    {
        ChartData data = Data(Series("A", 10, 20, 30), Series("B", 5, 5, 5));
        BarChart chart = Show(new BarChart { Data = data });
        List<(ChartDataValue Value, Rect Bounds)> bars = chart.GetBars().ToList();
        Assert.That(bars, Has.Count.EqualTo(6));
        (ChartDataValue _, Rect a0) = bars.Single(b => b.Value == data.Series[0].Values[0]);
        (ChartDataValue _, Rect b0) = bars.Single(b => b.Value == data.Series[1].Values[0]);
        Assert.That(b0.Left, Is.GreaterThanOrEqualTo(a0.Right), "B beside A");
        Assert.That(b0.Bottom, Is.EqualTo(a0.Bottom).Within(0.01), "both from zero");

        chart.Stacked = true;
        bars = chart.GetBars().ToList();
        (_, a0) = bars.Single(b => b.Value == data.Series[0].Values[0]);
        (_, b0) = bars.Single(b => b.Value == data.Series[1].Values[0]);
        Assert.That(b0.Left, Is.EqualTo(a0.Left).Within(0.01), "one bar per column");
        Assert.That(b0.Bottom, Is.EqualTo(a0.Top).Within(0.01), "B on top of A");
        Assert.That(chart.HitTestValue(b0.Center), Is.SameAs(data.Series[1].Values[0]));
        Assert.That(chart.HitTestValue(a0.Center), Is.SameAs(data.Series[0].Values[0]));
    }

    [AvaloniaTest]
    public void NegativeBarsGrowDownFromZero()
    {
        ChartData data = Data(Series("A", 100, -50));
        BarChart chart = Show(new BarChart { Data = data });
        Rect positive = chart.GetBars()[0].Bounds;
        Rect negative = chart.GetBars()[1].Bounds;
        Assert.That(negative.Top, Is.EqualTo(positive.Bottom).Within(0.01), "both meet at the zero line");
        Assert.That(negative.Height, Is.EqualTo(positive.Height / 2).Within(0.5));
        Assert.That(chart.HitTestValue(negative.Center), Is.SameAs(data.Series[0].Values[1]));
    }

    [AvaloniaTest]
    public void StackedNegativesStackDownward()
    {
        ChartData data = Data(Series("A", 10), Series("B", -10), Series("C", -10));
        BarChart chart = Show(new BarChart { Data = data, Stacked = true });
        Rect a = chart.GetBars()[0].Bounds;
        Rect b = chart.GetBars()[1].Bounds;
        Rect c = chart.GetBars()[2].Bounds;
        Assert.That(b.Top, Is.EqualTo(a.Bottom).Within(0.01));
        Assert.That(c.Top, Is.EqualTo(b.Bottom).Within(0.01));
    }

    [AvaloniaTest]
    public void HiddenColumnsAreLeftOut()
    {
        ChartData data = Data(Series("A", 1, 2, 3), Series("B", 1, 2, 3));
        data.Series[1].Values[1].Hidden = true;
        BarChart chart = Show(new BarChart { Data = data });
        Assert.That(chart.GetBars(), Has.Count.EqualTo(4), "column 1 of every series is hidden");
    }

    [AvaloniaTest]
    public void ClickingABarRaisesValueClicked()
    {
        ChartData data = Data(Series("A", 10, 20, 30));
        BarChart chart = new BarChart { Data = data };
        Window window = new Window { Width = 400, Height = 300, Content = chart };
        window.Show();
        MainWindowDriver.Settle();
        ChartDataValue? clicked = null;
        chart.ValueClicked += (_, v) => clicked = v;

        Point at = chart.TranslatePoint(chart.GetBars()[1].Bounds.Center, window)!.Value;
        window.MouseMove(at);
        MainWindowDriver.Settle(50);
        Assert.That(chart.Hovered, Is.SameAs(data.Series[0].Values[1]));
        Assert.That(ToolTip.GetTip(chart), Is.EqualTo("b\n20"));
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle(50);
        Assert.That(clicked, Is.SameAs(data.Series[0].Values[1]));
        window.Close();
    }

    [AvaloniaTest]
    public void OddDataDoesNotThrow()
    {
        ChartData[] cases =
        [
            new ChartData(),
            Data(new ChartDataSeries("empty")),
            Data(Series("one", 42)),
            Data(Series("zeros", 0, 0, 0)),
            Data(Series("negative", -5, -10)),
            Data(Series("odd", double.NaN, double.PositiveInfinity, 3)),
            Data(Series("short", 1), Series("long", 1, 2, 3)),
        ];
        foreach (ChartData data in cases.Append(null!))
        {
            foreach (ChartBase chart in new ChartBase[] { new BarChart { Data = data }, new BarChart { Data = data, Stacked = true }, new AreaChart { Data = data }, new AreaChart { Data = data, Stacked = false } })
            {
                Assert.DoesNotThrow(() =>
                {
                    Render(Show(chart));
                    chart.HitTestValue(new Point(100, 100));
                    Render(Show(chart, 0, 0));
                    chart.HitTestValue(new Point(0, 0));
                }, $"{chart.GetType().Name} with {data?.Series.FirstOrDefault()?.Name ?? "no data"}");
            }
        }
        BarChart single = Show(new BarChart { Data = Data(Series("one", 42)) });
        Assert.That(single.HitTestValue(single.GetBars()[0].Bounds.Center), Is.Not.Null);
    }

    [AvaloniaTest]
    public void StackedAreasSitOnEachOther()
    {
        ChartData data = Data(Series("A", 10, 10, 10), Series("B", 10, 20, 30));
        AreaChart chart = Show(new AreaChart { Data = data });
        Point a = chart.GetPoint(data.Series[0].Values[2])!.Value;
        Point b = chart.GetPoint(data.Series[1].Values[2])!.Value;
        Point a0 = chart.GetPoint(data.Series[0].Values[0])!.Value;
        Assert.That(b.X, Is.EqualTo(a.X).Within(0.01));
        Assert.That(b.Y, Is.LessThan(a.Y), "B is drawn above A");
        Assert.That(a.X, Is.GreaterThan(a0.X), "time goes right");

        // the band between A's top and B's top is B; below A's top is A
        Assert.That(chart.HitTestValue(new Point(b.X - 1, (a.Y + b.Y) / 2)), Is.SameAs(data.Series[1].Values[2]));
        Assert.That(chart.HitTestValue(new Point(a.X - 1, a.Y + 3)), Is.SameAs(data.Series[0].Values[2]));

        Assert.That(chart.GetPoint(data.Series[1].Values[0])!.Value.Y, Is.LessThan(a0.Y), "stacked, equal values are drawn one above the other");

        chart.Stacked = false;
        Assert.That(chart.GetPoint(data.Series[1].Values[0])!.Value.Y, Is.EqualTo(chart.GetPoint(data.Series[0].Values[0])!.Value.Y).Within(0.01),
            "unstacked, equal values overlap");
        chart.SelectedSeries = data.Series[0];
        Assert.That(chart.HitTestValue(new Point(a.X - 1, b.Y)), Is.SameAs(data.Series[0].Values[2]), "the selected series answers");
    }

    [AvaloniaTest]
    public void AreaPointsAreSpacedByDate()
    {
        ChartDataSeries series = new ChartDataSeries("dated");
        DateTime start = new DateTime(2026, 1, 1);
        foreach (int day in new[] { 0, 1, 10 })
        {
            series.Add(new ChartDataValue { Label = "d" + day, Value = 5, Date = start.AddDays(day) });
        }
        AreaChart chart = Show(new AreaChart { Data = Data(series) });
        double x0 = chart.GetPoint(series.Values[0])!.Value.X;
        double x1 = chart.GetPoint(series.Values[1])!.Value.X;
        double x2 = chart.GetPoint(series.Values[2])!.Value.X;
        Assert.That(x2 - x0, Is.EqualTo((x1 - x0) * 10).Within(0.5));
    }

    [AvaloniaTest]
    public void ValuesAddedInPlaceShowAfterRefresh()
    {
        ChartData data = Data(Series("A", 10));
        BarChart chart = Show(new BarChart { Data = data });
        data.Series[0].Values.Insert(0, new ChartDataValue("older", 5));
        chart.Refresh();
        Assert.That(chart.GetBars(), Has.Count.EqualTo(2));
        Assert.That(chart.GetBars()[0].Bounds.Left, Is.LessThan(chart.GetBars()[1].Bounds.Left), "in data order");
    }

    [Test]
    public void AxisScaleCoversTheRangeAndZero()
    {
        AxisScale scale = AxisScale.Create(120, 980);
        Assert.That(scale.Min, Is.EqualTo(0));
        Assert.That(scale.Max, Is.GreaterThanOrEqualTo(980));
        Assert.That(scale.Ticks().Count(), Is.InRange(3, 12));
        Assert.That(scale.Ticks(), Does.Contain(0d));

        AxisScale negative = AxisScale.Create(-1234, 50);
        Assert.That(negative.Min, Is.LessThanOrEqualTo(-1234));
        Assert.That(negative.Ticks(), Does.Contain(0d));

        AxisScale empty = AxisScale.Create(0, 0);
        Assert.That(empty.Max, Is.GreaterThan(empty.Min));
        AxisScale nan = AxisScale.Create(double.NaN, double.PositiveInfinity);
        Assert.That(nan.Max, Is.GreaterThan(nan.Min));
    }

    [Test]
    public void ChartDataExportsCsv()
    {
        ChartData data = Data(Series("A", 1, 2), Series("B, quoted", 3, 4));
        Assert.That(data.ToCsv().ReplaceLineEndings("\n"), Is.EqualTo("Label,A,\"B, quoted\"\na,1,3\nb,2,4\n"));
    }

    private static ChartData Data(params ChartDataSeries[] series)
    {
        ChartData data = new ChartData();
        foreach (ChartDataSeries s in series)
        {
            data.AddSeries(s);
        }
        return data;
    }

    /// <summary>A series named <paramref name="name"/> with columns labeled a, b, c...</summary>
    private static ChartDataSeries Series(string name, params double[] values)
    {
        ChartDataSeries series = new ChartDataSeries(name);
        for (int i = 0; i < values.Length; i++)
        {
            series.Add(new ChartDataValue(((char)('a' + i)).ToString(), values[i]));
        }
        return series;
    }

    /// <summary>Lays <paramref name="chart"/> out at the given size, without a window.</summary>
    private static T Show<T>(T chart, double width = 400, double height = 300) where T : Control
    {
        chart.Measure(new Size(width, height));
        chart.Arrange(new Rect(0, 0, width, height));
        return chart;
    }

    private static void Render(Control chart)
    {
        using RenderTargetBitmap bitmap = new RenderTargetBitmap(new PixelSize(400, 300));
        bitmap.Render(chart);
    }
}
