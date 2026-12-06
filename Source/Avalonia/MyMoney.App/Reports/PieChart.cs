using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

namespace MyMoney.App.Reports;

/// <summary>One slice of a <see cref="PieChart"/>.</summary>
public sealed class ChartValue
{
    public string Label { get; init; } = string.Empty;
    public double Value { get; init; }
    public Color Color { get; init; }
    public object? UserData { get; init; }
}

/// <summary>A pie chart of positive values, with a tooltip per slice and a click event.</summary>
public sealed class PieChart : Control, ICustomHitTest
{
    private ChartValue? hover;

    public PieChart()
    {
        this.Width = 300;
        this.Height = 300;
        this.Cursor = new Cursor(StandardCursorType.Hand);
    }

    public IList<ChartValue> Values { get; } = new List<ChartValue>();

    /// <summary>Formats a slice's tooltip.</summary>
    public Func<ChartValue, string>? ToolTipText { get; set; }

    public event EventHandler<ChartValue>? SliceClicked;

    private IEnumerable<(ChartValue Value, double Start, double Sweep)> Slices()
    {
        List<ChartValue> values = this.Values.Where(v => v.Value > 0).ToList();
        double total = values.Sum(v => v.Value);
        double start = -Math.PI / 2;
        foreach (ChartValue v in values)
        {
            double sweep = total == 0 ? 0 : v.Value / total * Math.PI * 2;
            yield return (v, start, sweep);
            start += sweep;
        }
    }

    public override void Render(DrawingContext context)
    {
        Point center = new Point(this.Bounds.Width / 2, this.Bounds.Height / 2);
        double radius = Math.Min(center.X, center.Y) - 4;
        if (radius <= 0)
        {
            return;
        }
        foreach ((ChartValue value, double start, double sweep) in this.Slices())
        {
            IBrush fill = new SolidColorBrush(value.Color, value == this.hover ? 1 : 0.85);
            Pen edge = new Pen(Brushes.White, 1);
            if (sweep >= Math.PI * 2 - 1e-9)
            {
                context.DrawEllipse(fill, edge, center, radius, radius);
                continue;
            }
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext g = geometry.Open())
            {
                g.BeginFigure(center, true);
                g.LineTo(PointOn(center, radius, start));
                g.ArcTo(PointOn(center, radius, start + sweep), new Size(radius, radius), 0, sweep > Math.PI, SweepDirection.Clockwise);
                g.EndFigure(true);
            }
            context.DrawGeometry(fill, edge, geometry);
        }
    }

    private static Point PointOn(Point center, double radius, double angle)
        => new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));

    /// <summary>The whole square is hit-testable, so pointer events reach the slices.</summary>
    public bool HitTest(Point point) => new Rect(this.Bounds.Size).Contains(point);

    /// <summary>The slice under <paramref name="point"/>, if any.</summary>
    public ChartValue? HitTestSlice(Point point)
    {
        Point center = new Point(this.Bounds.Width / 2, this.Bounds.Height / 2);
        double radius = Math.Min(center.X, center.Y) - 4;
        Vector d = point - center;
        if (d.Length > radius)
        {
            return null;
        }
        double angle = Math.Atan2(d.Y, d.X);
        foreach ((ChartValue value, double start, double sweep) in this.Slices())
        {
            // normalize the angle into [start, start + 2π)
            double a = angle;
            while (a < start)
            {
                a += Math.PI * 2;
            }
            while (a >= start + Math.PI * 2)
            {
                a -= Math.PI * 2;
            }
            if (a < start + sweep)
            {
                return value;
            }
        }
        return null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        ChartValue? slice = this.HitTestSlice(e.GetPosition(this));
        if (slice != this.hover)
        {
            this.hover = slice;
            ToolTip.SetTip(this, slice == null ? null : this.ToolTipText?.Invoke(slice) ?? slice.Label);
            ToolTip.SetIsOpen(this, slice != null);
            this.InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        this.hover = null;
        ToolTip.SetIsOpen(this, false);
        this.InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left && this.HitTestSlice(e.GetPosition(this)) is ChartValue slice)
        {
            this.SliceClicked?.Invoke(this, slice);
        }
    }
}
