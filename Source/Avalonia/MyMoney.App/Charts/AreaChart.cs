using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace MyMoney.App.Charts;

/// <summary>
/// An area chart of one or more series over time (the Avalonia counterpart of the WPF AreaChart used by the trend graph
/// and the cash flow forecast). Points are spaced by <see cref="ChartDataValue.Date"/> when every value has one, else
/// evenly by index. With <see cref="Stacked"/> each series is drawn on top of the ones before it (values at the same
/// index add up); otherwise every series is a translucent area from zero, the <see cref="SelectedSeries"/> in front.
/// A value axis is on the left, the first series' labels along the bottom, and a legend on top whose entries select a
/// series. Hovering shows a marker and a tooltip for the nearest point; clicking raises
/// <see cref="ChartBase.ValueClicked"/>.
/// </summary>
public sealed class AreaChart : ChartBase
{
    /// <summary>Whether series are stacked on each other instead of overlapping.</summary>
    public static readonly StyledProperty<bool> StackedProperty = AvaloniaProperty.Register<AreaChart, bool>(nameof(Stacked), true);

    /// <summary>Whether the legend is drawn (default true).</summary>
    public static readonly StyledProperty<bool> ShowLegendProperty = AvaloniaProperty.Register<AreaChart, bool>(nameof(ShowLegend), true);

    /// <summary>The series in front, whose values the pointer shows when areas overlap.</summary>
    public static readonly StyledProperty<ChartDataSeries?> SelectedSeriesProperty = AvaloniaProperty.Register<AreaChart, ChartDataSeries?>(nameof(SelectedSeries));

    static AreaChart()
    {
        AffectsRender<AreaChart>(StackedProperty, ShowLegendProperty, SelectedSeriesProperty);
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

    /// <inheritdoc cref="SelectedSeriesProperty"/>
    public ChartDataSeries? SelectedSeries
    {
        get => this.GetValue(SelectedSeriesProperty);
        set => this.SetValue(SelectedSeriesProperty, value);
    }

    /// <summary>Where value <paramref name="value"/> is drawn (the top of its area), or null when it is not drawn.</summary>
    public Point? GetPoint(ChartDataValue value)
    {
        foreach (Area area in this.Layout().Areas)
        {
            int i = area.Series.Values.IndexOf(value);
            if (i >= 0)
            {
                return area.Tops[i];
            }
        }
        return null;
    }

    /// <inheritdoc />
    public override ChartDataValue? HitTestValue(Point point)
    {
        ChartLayout layout = this.Layout();
        if (layout.Areas.Count == 0 || !layout.Plot.Inflate(2).Contains(point))
        {
            return null;
        }
        if (!this.Stacked)
        {
            Area? front = layout.Areas.FirstOrDefault(a => a.Series == this.SelectedSeries) ?? layout.Areas[^1];
            return front.Series.Values[Nearest(front, point.X)];
        }

        // stacked: the band under the pointer, else the band edge nearest to it
        ChartDataValue? best = null;
        double bestDistance = double.MaxValue;
        foreach (Area area in layout.Areas)
        {
            int i = Nearest(area, point.X);
            double top = area.Tops[i].Y;
            double bottom = area.Bases[i].Y;
            double distance = point.Y >= Math.Min(top, bottom) && point.Y <= Math.Max(top, bottom)
                ? 0
                : Math.Min(Math.Abs(point.Y - top), Math.Abs(point.Y - bottom));
            if (distance < bestDistance || (distance == 0 && bestDistance == 0))
            {
                bestDistance = distance;
                best = area.Series.Values[i];
            }
        }
        return best;
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        ChartLayout layout = this.Layout();
        if (layout.Areas.Count == 0)
        {
            return; // no data: nothing to draw, not even an axis
        }
        Rect content = this.ContentRect;
        DrawLegend(context, layout.Legend);
        this.DrawValueAxis(context, layout.Scale, layout.Plot, layout.ToY);

        // overlapping areas: the selected one last, so it is in front
        IEnumerable<Area> order = this.Stacked
            ? layout.Areas
            : layout.Areas.Where(a => a.Series != this.SelectedSeries).Concat(layout.Areas.Where(a => a.Series == this.SelectedSeries));
        foreach (Area area in order)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext g = geometry.Open())
            {
                g.BeginFigure(area.Bases[0], true);
                foreach (Point top in area.Tops)
                {
                    g.LineTo(top);
                }
                for (int i = area.Bases.Count - 1; i >= 0; i--)
                {
                    g.LineTo(area.Bases[i]);
                }
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(area.Color, this.Stacked ? 0.85 : 0.63), null, geometry);

            StreamGeometry outline = new StreamGeometry();
            using (StreamGeometryContext g = outline.Open())
            {
                g.BeginFigure(area.Tops[0], false);
                foreach (Point top in area.Tops.Skip(1))
                {
                    g.LineTo(top);
                }
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(new SolidColorBrush(ChartColors.Darken(area.Color, 0.25)), 1.5), outline);
        }

        this.DrawColumnLabels(context, layout.Labels, layout.Plot.Bottom + LabelGap, content.Left, content.Right);

        if (this.Hovered is ChartDataValue hovered && layout.Areas.FirstOrDefault(a => a.Series.Values.Contains(hovered)) is Area hoveredArea)
        {
            Point at = hoveredArea.Tops[hoveredArea.Series.Values.IndexOf(hovered)];
            context.DrawLine(new Pen(this.TextBrush, 1, new DashStyle([2, 2], 0)), new Point(at.X, layout.Plot.Top), new Point(at.X, layout.Plot.Bottom));
            StreamGeometry diamond = new StreamGeometry();
            using (StreamGeometryContext g = diamond.Open())
            {
                g.BeginFigure(new Point(at.X, at.Y - 5), true);
                g.LineTo(new Point(at.X + 5, at.Y));
                g.LineTo(new Point(at.X, at.Y + 5));
                g.LineTo(new Point(at.X - 5, at.Y));
                g.EndFigure(true);
            }
            context.DrawGeometry(Brushes.Red, null, diamond);
        }
    }

    /// <inheritdoc />
    protected override bool OnBackgroundClicked(Point point)
    {
        // a legend entry selects its series
        ChartLayout layout = this.Layout();
        foreach (LegendItem item in layout.Legend)
        {
            if (item.Bounds.Contains(point) && item.Index < layout.LegendSeries.Count)
            {
                this.SelectedSeries = layout.LegendSeries[item.Index];
                return true;
            }
        }
        return false;
    }

    private static int Nearest(Area area, double x)
    {
        int best = 0;
        for (int i = 1; i < area.Tops.Count; i++)
        {
            if (Math.Abs(area.Tops[i].X - x) < Math.Abs(area.Tops[best].X - x))
            {
                best = i;
            }
        }
        return best;
    }

    private static double SignedValue(ChartDataSeries series, ChartDataValue value)
        => double.IsFinite(value.Value) ? (series.Flipped ? -value.Value : value.Value) : 0;

    /// <summary>Computes where everything goes for the current size and data (cheap, so done on each render and hit test).</summary>
    private ChartLayout Layout()
    {
        ChartLayout layout = new ChartLayout();
        Rect content = this.ContentRect;
        List<(ChartDataSeries Series, int Index)> series = (this.Data?.Series ?? [])
            .Select((s, i) => (s, i))
            .Where(p => p.s.Values.Count > 0)
            .ToList();
        int count = series.Count == 0 ? 0 : series.Max(p => p.Series.Values.Count);
        bool byDate = series.Count > 0 && series.All(p => p.Series.Values.All(v => v.Date.HasValue));

        // values relative to each area's base (the stack below it, or zero)
        double[] stack = new double[count];
        List<(double[] From, double[] To)> levels = [];
        double min = 0;
        double max = 0;
        foreach ((ChartDataSeries s, _) in series)
        {
            double[] from = new double[s.Values.Count];
            double[] to = new double[s.Values.Count];
            for (int i = 0; i < s.Values.Count; i++)
            {
                double v = SignedValue(s, s.Values[i]);
                from[i] = this.Stacked ? stack[i] : 0;
                to[i] = from[i] + v;
                if (this.Stacked)
                {
                    stack[i] = to[i];
                }
                min = Math.Min(min, Math.Min(from[i], to[i]));
                max = Math.Max(max, Math.Max(from[i], to[i]));
            }
            levels.Add((from, to));
        }
        layout.Scale = AxisScale.Create(min, max);

        if (this.ShowLegend && series.Count > 0)
        {
            layout.Legend = this.LayoutLegend(
                series.Select(p => (p.Series.DisplayName, ChartColors.GetColor(p.Series, p.Index), p.Series == this.SelectedSeries)).ToList(),
                content.TopLeft, content.Width);
            layout.LegendSeries = series.Select(p => p.Series).ToList();
        }
        double legendHeight = layout.Legend.Count > 0 ? LegendHeight(layout.Legend, content.TopLeft) + LabelGap : 0;
        double labelHeight = this.MakeText("0").Height;
        double axisWidth = this.MeasureAxisLabels(layout.Scale) + LabelGap;
        Rect plot = new Rect(content.Left + axisWidth, content.Top + legendHeight + labelHeight / 2,
            Math.Max(0, content.Width - axisWidth - labelHeight), Math.Max(0, content.Height - legendHeight - labelHeight * 1.5 - LabelGap));
        layout.Plot = plot;
        AxisScale scale = layout.Scale;
        layout.ToY = v => plot.Bottom - (v - scale.Min) / (scale.Max - scale.Min) * plot.Height;
        if (series.Count == 0 || plot.Width <= 0 || plot.Height <= 0)
        {
            return layout;
        }

        DateTime first = byDate ? series.Min(p => p.Series.Values.Min(v => v.Date!.Value)) : default;
        DateTime last = byDate ? series.Max(p => p.Series.Values.Max(v => v.Date!.Value)) : default;
        double ToX(ChartDataValue value, int index)
        {
            double fraction;
            if (byDate)
            {
                double span = (last - first).TotalSeconds;
                fraction = span <= 0 ? 0.5 : (value.Date!.Value - first).TotalSeconds / span;
            }
            else
            {
                fraction = count <= 1 ? 0.5 : (double)index / (count - 1);
            }
            return plot.Left + fraction * plot.Width;
        }

        for (int k = 0; k < series.Count; k++)
        {
            (ChartDataSeries s, int index) = series[k];
            (double[] from, double[] to) = levels[k];
            Area area = new Area(s, ChartColors.GetColor(s, index));
            for (int i = 0; i < s.Values.Count; i++)
            {
                double x = ToX(s.Values[i], i);
                area.Tops.Add(new Point(x, layout.ToY(to[i])));
                area.Bases.Add(new Point(x, layout.ToY(from[i])));
            }
            if (area.Tops.Count == 1)
            {
                // a single point: a band across the plot, hit-testable everywhere
                area.Tops[0] = new Point(plot.Left, area.Tops[0].Y);
                area.Bases[0] = new Point(plot.Left, area.Bases[0].Y);
                area.Tops.Add(new Point(plot.Right, area.Tops[0].Y));
                area.Bases.Add(new Point(plot.Right, area.Bases[0].Y));
            }
            layout.Areas.Add(area);
        }

        ChartDataSeries labeled = series[0].Series;
        for (int i = 0; i < labeled.Values.Count; i++)
        {
            ChartDataValue value = labeled.Values[i];
            string text = !string.IsNullOrEmpty(value.Label) ? value.Label : value.Date?.ToShortDateString() ?? string.Empty;
            layout.Labels.Add((text, labeled.Values.Count == 1 ? plot.Center.X : ToX(value, i)));
        }
        return layout;
    }

    private sealed class Area(ChartDataSeries series, Color color)
    {
        public ChartDataSeries Series { get; } = series;
        public Color Color { get; } = color;
        public List<Point> Tops { get; } = [];
        public List<Point> Bases { get; } = [];
    }

    private sealed class ChartLayout
    {
        public AxisScale Scale { get; set; } = AxisScale.Create(0, 0);
        public Rect Plot { get; set; }
        public Func<double, double> ToY { get; set; } = v => 0;
        public List<Area> Areas { get; } = [];
        public List<(string Text, double X)> Labels { get; } = [];
        public List<LegendItem> Legend { get; set; } = [];
        public List<ChartDataSeries> LegendSeries { get; set; } = [];
    }
}
