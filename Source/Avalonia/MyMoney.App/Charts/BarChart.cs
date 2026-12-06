using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace MyMoney.App.Charts;

/// <summary>
/// A column chart of one or more series (the Avalonia counterpart of the WPF AnimatingBarChart, without the animation).
/// Each column index of <see cref="ChartBase.Data"/> is a slot along the bottom, labeled with the first series' labels.
/// Several series are drawn side by side in each slot (<see cref="Stacked"/> false) or stacked in one bar, positive
/// values upward and negative ones downward from zero (<see cref="Stacked"/> true). A value axis with ticks and grid lines
/// is on the left. Hovering a bar segment shows a tooltip; clicking raises <see cref="ChartBase.ValueClicked"/>.
/// </summary>
public sealed class BarChart : ChartBase
{
    /// <summary>Whether series are stacked in one bar per column instead of side by side.</summary>
    public static readonly StyledProperty<bool> StackedProperty = AvaloniaProperty.Register<BarChart, bool>(nameof(Stacked));

    /// <summary>Whether a legend of the series names is drawn above the chart.</summary>
    public static readonly StyledProperty<bool> ShowLegendProperty = AvaloniaProperty.Register<BarChart, bool>(nameof(ShowLegend));

    /// <summary>Bars are hit-testable at least this tall, so a zero or tiny value can still be pointed at.</summary>
    private const double MinHitHeight = 4;

    /// <summary>The widest a bar gets.</summary>
    private const double MaxBarWidth = 120;

    static BarChart()
    {
        AffectsRender<BarChart>(StackedProperty, ShowLegendProperty);
    }

    /// <inheritdoc cref="StackedProperty"/>
    public bool Stacked
    {
        get => this.GetValue(StackedProperty);
        set => this.SetValue(StackedProperty, value);
    }

    /// <inheritdoc cref="ShowLegendProperty"/>
    public bool ShowLegend
    {
        get => this.GetValue(ShowLegendProperty);
        set => this.SetValue(ShowLegendProperty, value);
    }

    /// <summary>The rectangle drawn for each visible value, in drawing order (for hit testing and tests).</summary>
    public IReadOnlyList<(ChartDataValue Value, Rect Bounds)> GetBars() => this.Layout().Bars.Select(b => (b.Value, b.Bounds)).ToList();

    /// <inheritdoc />
    public override ChartDataValue? HitTestValue(Point point)
    {
        foreach (Bar bar in this.Layout().Bars)
        {
            Rect hit = bar.Bounds;
            if (hit.Height < MinHitHeight)
            {
                hit = new Rect(hit.X, hit.Center.Y - MinHitHeight / 2, hit.Width, MinHitHeight);
            }
            if (hit.Contains(point))
            {
                return bar.Value;
            }
        }
        return null;
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ChartLayout layout = this.Layout();
        if (layout.Bars.Count == 0)
        {
            return; // no data: nothing to draw, not even an axis
        }
        DrawLegend(context, layout.Legend);
        this.DrawValueAxis(context, layout.Scale, layout.Plot, layout.ToY);
        foreach (Bar bar in layout.Bars)
        {
            if (bar.Bounds.Width <= 0 || bar.Bounds.Height <= 0)
            {
                continue;
            }
            bool hovered = bar.Value == this.Hovered;
            Color fill = bar.Color;
            IPen? edge = hovered ? new Pen(this.TextBrush, 1.5) : bar.Bounds.Width > 6 ? new Pen(new SolidColorBrush(ChartColors.Darken(fill, 0.25)), 1) : null;
            context.DrawRectangle(new SolidColorBrush(fill, hovered ? 1 : 0.9), edge, bar.Bounds);
        }
        this.DrawColumnLabels(context, layout.Labels, layout.Plot.Bottom + LabelGap, this.ContentRect.Left, this.ContentRect.Right);
    }

    /// <summary>Computes where everything goes for the current size and data (cheap, so done on each render and hit test).</summary>
    private ChartLayout Layout()
    {
        ChartLayout layout = new ChartLayout();
        Rect content = this.ContentRect;
        ChartData? data = this.Data;
        List<ChartDataSeries> series = data?.Series.ToList() ?? [];
        int columnCount = data?.ColumnCount ?? 0;
        List<int> columns = Enumerable.Range(0, columnCount).Where(i => !data!.IsColumnHidden(i)).ToList();

        // value range
        double min = 0;
        double max = 0;
        foreach (int column in columns)
        {
            double up = 0;
            double down = 0;
            foreach (ChartDataSeries s in series)
            {
                if (column < s.Values.Count)
                {
                    double v = SignedValue(s, s.Values[column]);
                    if (this.Stacked)
                    {
                        if (v >= 0)
                        {
                            up += v;
                        }
                        else
                        {
                            down += v;
                        }
                    }
                    else
                    {
                        max = Math.Max(max, v);
                        min = Math.Min(min, v);
                    }
                }
            }
            max = Math.Max(max, up);
            min = Math.Min(min, down);
        }
        layout.Scale = AxisScale.Create(min, max);

        // the legend on top, column labels at the bottom, value labels on the left
        if (this.ShowLegend)
        {
            layout.Legend = this.LayoutLegend(series.Select((s, i) => (s.DisplayName, ChartColors.GetColor(s, i), false)).ToList(), content.TopLeft, content.Width);
        }
        double legendHeight = layout.Legend.Count > 0 ? LegendHeight(layout.Legend, content.TopLeft) + LabelGap : 0;
        double labelHeight = this.MakeText("0").Height;
        double axisWidth = this.MeasureAxisLabels(layout.Scale) + LabelGap;
        Rect plot = new Rect(content.Left + axisWidth, content.Top + legendHeight + labelHeight / 2,
            Math.Max(0, content.Width - axisWidth - 1), Math.Max(0, content.Height - legendHeight - labelHeight * 1.5 - LabelGap));
        layout.Plot = plot;
        AxisScale scale = layout.Scale;
        layout.ToY = v => plot.Bottom - (v - scale.Min) / (scale.Max - scale.Min) * plot.Height;
        if (columns.Count == 0 || series.Count == 0 || plot.Width <= 0 || plot.Height <= 0)
        {
            return layout;
        }

        double slot = plot.Width / columns.Count;
        double gap = Math.Min(slot * 0.25, 40);
        int barsPerSlot = this.Stacked ? 1 : series.Count;
        double innerGap = barsPerSlot > 1 && slot - gap > barsPerSlot * 6 ? 2 : 0;
        // bars stay narrow enough to read as bars when there are few columns
        double barWidth = Math.Clamp((slot - gap - innerGap * (barsPerSlot - 1)) / barsPerSlot, 1, MaxBarWidth);
        double groupWidth = barWidth * barsPerSlot + innerGap * (barsPerSlot - 1);
        double zero = layout.ToY(0);

        for (int c = 0; c < columns.Count; c++)
        {
            int column = columns[c];
            double slotLeft = plot.Left + (c + 0.5) * slot - groupWidth / 2;
            layout.Labels.Add((data!.GetColumnLabel(column), plot.Left + (c + 0.5) * slot));
            double up = 0;
            double down = 0;
            for (int s = 0; s < series.Count; s++)
            {
                ChartDataSeries current = series[s];
                if (column >= current.Values.Count)
                {
                    continue;
                }
                ChartDataValue value = current.Values[column];
                double v = SignedValue(current, value);
                double from;
                double to;
                double x;
                if (this.Stacked)
                {
                    x = slotLeft;
                    if (v >= 0)
                    {
                        from = up;
                        up += v;
                        to = up;
                    }
                    else
                    {
                        from = down;
                        down += v;
                        to = down;
                    }
                }
                else
                {
                    x = slotLeft + s * (barWidth + innerGap);
                    from = 0;
                    to = v;
                }
                double y1 = layout.ToY(from);
                double y2 = layout.ToY(to);
                Rect bounds = new Rect(x, Math.Min(y1, y2), barWidth, Math.Abs(y2 - y1));
                if (bounds.Height == 0)
                {
                    bounds = new Rect(x, zero, barWidth, 0);
                }
                layout.Bars.Add(new Bar(value, bounds, value.Color ?? ChartColors.GetColor(current, s)));
            }
        }
        return layout;
    }

    private static double SignedValue(ChartDataSeries series, ChartDataValue value)
        => double.IsFinite(value.Value) ? (series.Flipped ? -value.Value : value.Value) : 0;

    private sealed record Bar(ChartDataValue Value, Rect Bounds, Color Color);

    private sealed class ChartLayout
    {
        public AxisScale Scale { get; set; } = AxisScale.Create(0, 0);
        public Rect Plot { get; set; }
        public Func<double, double> ToY { get; set; } = v => 0;
        public List<Bar> Bars { get; } = [];
        public List<(string Text, double X)> Labels { get; } = [];
        public List<LegendItem> Legend { get; set; } = [];
    }
}
