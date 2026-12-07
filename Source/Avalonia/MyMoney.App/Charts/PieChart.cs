using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace MyMoney.App.Charts;

/// <summary>
/// A pie of the first series' values (replaces the WPF AnimatingPieChart, without the animation): a slice per value
/// that is not <see cref="ChartDataValue.Hidden"/>, sized by its absolute amount, clockwise from the top in the order given.
/// </summary>
public sealed class PieChart : ChartBase
{
    /// <summary>The slices drawn: value, start angle and sweep (radians, clockwise from the top).</summary>
    public IReadOnlyList<(ChartDataValue Value, double Start, double Sweep)> GetSlices() => this.Layout().Slices;

    /// <summary>A point inside the slice of <paramref name="value"/> (halfway out, mid angle), or null when it isn't drawn.</summary>
    public Point? GetSliceCenter(ChartDataValue value)
    {
        PieLayout layout = this.Layout();
        foreach ((ChartDataValue v, double start, double sweep) in layout.Slices)
        {
            if (v == value)
            {
                return PointAt(layout.Center, layout.Radius / 2, start + sweep / 2);
            }
        }
        return null;
    }

    /// <inheritdoc />
    public override ChartDataValue? HitTestValue(Point point)
    {
        PieLayout layout = this.Layout();
        Vector offset = point - layout.Center;
        if (layout.Radius <= 0 || offset.Length > layout.Radius)
        {
            return null;
        }
        // angle clockwise from the top
        double angle = Math.Atan2(offset.X, -offset.Y);
        if (angle < 0)
        {
            angle += 2 * Math.PI;
        }
        foreach ((ChartDataValue v, double start, double sweep) in layout.Slices)
        {
            if (angle >= start && angle < start + sweep)
            {
                return v;
            }
        }
        return null;
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        PieLayout layout = this.Layout();
        int index = 0;
        foreach ((ChartDataValue value, double start, double sweep) in layout.Slices)
        {
            Color color = value.Color ?? ChartColors.GetColor(index);
            index++;
            IBrush fill = new SolidColorBrush(color);
            IPen pen = new Pen(new SolidColorBrush(ChartColors.Darken(color, 0.25)), value == this.Hovered ? 2.5 : 1);
            if (sweep >= 2 * Math.PI - 1e-9)
            {
                context.DrawEllipse(fill, pen, layout.Center, layout.Radius, layout.Radius);
                continue;
            }
            StreamGeometry slice = new StreamGeometry();
            using (StreamGeometryContext g = slice.Open())
            {
                g.BeginFigure(layout.Center, true);
                g.LineTo(PointAt(layout.Center, layout.Radius, start));
                g.ArcTo(PointAt(layout.Center, layout.Radius, start + sweep), new Size(layout.Radius, layout.Radius), 0,
                    sweep > Math.PI, SweepDirection.Clockwise);
                g.EndFigure(true);
            }
            context.DrawGeometry(fill, pen, slice);
        }
    }

    private static Point PointAt(Point center, double radius, double angle)
        => new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));

    private PieLayout Layout()
    {
        Rect content = this.ContentRect;
        PieLayout layout = new PieLayout
        {
            Center = content.Center,
            Radius = Math.Max(0, Math.Min(content.Width, content.Height) / 2 - 2),
        };
        List<ChartDataValue> values = (this.Data?.Series.FirstOrDefault()?.Values ?? [])
            .Where(v => !v.Hidden && double.IsFinite(v.Value) && v.Value != 0)
            .ToList();
        double total = values.Sum(v => Math.Abs(v.Value));
        if (total <= 0)
        {
            return layout;
        }
        double angle = 0;
        foreach (ChartDataValue v in values)
        {
            double sweep = 2 * Math.PI * Math.Abs(v.Value) / total;
            layout.Slices.Add((v, angle, sweep));
            angle += sweep;
        }
        return layout;
    }

    private sealed class PieLayout
    {
        public Point Center { get; set; }
        public double Radius { get; set; }
        public List<(ChartDataValue Value, double Start, double Sweep)> Slices { get; } = [];
    }
}
