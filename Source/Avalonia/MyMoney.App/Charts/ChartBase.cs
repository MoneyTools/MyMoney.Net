using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

namespace MyMoney.App.Charts;

/// <summary>
/// What <see cref="BarChart"/> and <see cref="AreaChart"/> share: the data, text and line styling, a value axis, and the
/// pointer handling (a tooltip for the value under the pointer, and a click event). Charts draw themselves in
/// <see cref="Control.Render"/>; after changing <see cref="Data"/> in place call <see cref="Refresh"/>.
/// </summary>
public abstract class ChartBase : Control, ICustomHitTest
{
    /// <summary>The text color (inherited, like a TextBlock's).</summary>
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<ChartBase>();

    /// <summary>The label font size (inherited).</summary>
    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<ChartBase>();

    /// <summary>The label font (inherited).</summary>
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ChartBase>();

    /// <summary>The brush of the grid lines.</summary>
    public static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<ChartBase, IBrush?>(nameof(LineBrush));

    /// <summary>The space between the control's edges and the chart.</summary>
    public static readonly StyledProperty<Thickness> PaddingProperty = AvaloniaProperty.Register<ChartBase, Thickness>(nameof(Padding));

    /// <summary>The data drawn.</summary>
    public static readonly StyledProperty<ChartData?> DataProperty = AvaloniaProperty.Register<ChartBase, ChartData?>(nameof(Data));

    /// <summary>Gap between labels and what they label.</summary>
    protected const double LabelGap = 6;

    private ChartDataValue? hovered;

    static ChartBase()
    {
        AffectsRender<ChartBase>(ForegroundProperty, FontSizeProperty, FontFamilyProperty, LineBrushProperty, PaddingProperty, DataProperty);
    }

    /// <summary>Creates a chart with a hand cursor (values can be clicked).</summary>
    protected ChartBase()
    {
        this.Cursor = new Cursor(StandardCursorType.Hand);
        this.ClipToBounds = true;
    }

    /// <inheritdoc cref="ForegroundProperty"/>
    public IBrush? Foreground
    {
        get => this.GetValue(ForegroundProperty);
        set => this.SetValue(ForegroundProperty, value);
    }

    /// <inheritdoc cref="FontSizeProperty"/>
    public double FontSize
    {
        get => this.GetValue(FontSizeProperty);
        set => this.SetValue(FontSizeProperty, value);
    }

    /// <inheritdoc cref="FontFamilyProperty"/>
    public FontFamily FontFamily
    {
        get => this.GetValue(FontFamilyProperty);
        set => this.SetValue(FontFamilyProperty, value);
    }

    /// <inheritdoc cref="LineBrushProperty"/>
    public IBrush? LineBrush
    {
        get => this.GetValue(LineBrushProperty);
        set => this.SetValue(LineBrushProperty, value);
    }

    /// <inheritdoc cref="PaddingProperty"/>
    public Thickness Padding
    {
        get => this.GetValue(PaddingProperty);
        set => this.SetValue(PaddingProperty, value);
    }

    /// <inheritdoc cref="DataProperty"/>
    public ChartData? Data
    {
        get => this.GetValue(DataProperty);
        set => this.SetValue(DataProperty, value);
    }

    /// <summary>The .NET format of the value axis labels (default "N0").</summary>
    public string AxisFormat { get; set; } = "N0";

    /// <summary>
    /// Makes a value's tooltip: a string or a control. Null shows the value's label and amount; a generator that returns
    /// null shows no tooltip.
    /// </summary>
    public Func<ChartDataValue, object?>? ToolTipGenerator { get; set; }

    /// <summary>The value under the pointer, if any.</summary>
    public ChartDataValue? Hovered => this.hovered;

    /// <summary>Raised when the pointer moves onto another value (or off every value: then the argument is null).</summary>
    public event EventHandler<ChartDataValue?>? ValueHovered;

    /// <summary>Raised when a value is clicked (left button), with the value.</summary>
    public event EventHandler<ChartDataValue>? ValueClicked;

    /// <summary>Redraws the chart after its <see cref="Data"/> changed in place (values added, say).</summary>
    public void Refresh()
    {
        if (this.hovered != null && !this.Contains(this.hovered))
        {
            this.SetHovered(null);
        }
        this.InvalidateVisual();
    }

    /// <summary>The value drawn under <paramref name="point"/> (in the chart's coordinates), or null.</summary>
    public abstract ChartDataValue? HitTestValue(Point point);

    /// <summary>The whole control is hit-testable, so pointer events reach the values wherever they are drawn.</summary>
    public bool HitTest(Point point) => new Rect(this.Bounds.Size).Contains(point);

    /// <summary>The text brush: <see cref="Foreground"/>, else gray.</summary>
    protected IBrush TextBrush => this.Foreground ?? Brushes.Gray;

    /// <summary>The grid line pen: <see cref="LineBrush"/>, else a faint version of the text color.</summary>
    protected IPen GridPen => new Pen(this.LineBrush ?? new SolidColorBrush(Colors.Gray, 0.35), 1);

    /// <summary>Lays out <paramref name="text"/> in the chart's font.</summary>
    protected FormattedText MakeText(string text, IBrush? brush = null, FontWeight weight = FontWeight.Normal)
        => new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(this.FontFamily, FontStyle.Normal, weight), this.FontSize > 0 ? this.FontSize : 12, brush ?? this.TextBrush);

    /// <summary>The chart area inside <see cref="Padding"/>.</summary>
    protected Rect ContentRect
    {
        get
        {
            Thickness p = this.Padding;
            return new Rect(p.Left, p.Top, Math.Max(0, this.Bounds.Width - p.Left - p.Right), Math.Max(0, this.Bounds.Height - p.Top - p.Bottom));
        }
    }

    /// <summary>Whether <paramref name="value"/> is one of the values currently drawn.</summary>
    protected bool Contains(ChartDataValue value)
    {
        if (this.Data is not ChartData data)
        {
            return false;
        }
        foreach (ChartDataSeries series in data.Series)
        {
            if (series.Values.Contains(value))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Measures the value axis labels for <paramref name="scale"/>, so the plot can start right of the widest.
    /// </summary>
    protected double MeasureAxisLabels(AxisScale scale)
    {
        double width = 0;
        foreach (double tick in scale.Ticks())
        {
            width = Math.Max(width, this.MakeText(tick.ToString(this.AxisFormat, CultureInfo.CurrentCulture)).Width);
        }
        return width;
    }

    /// <summary>Draws the value axis: a label and a grid line per tick, and a stronger zero line.</summary>
    protected void DrawValueAxis(DrawingContext context, AxisScale scale, Rect plot, Func<double, double> toY)
    {
        IPen grid = this.GridPen;
        string? previous = null;
        foreach (double tick in scale.Ticks())
        {
            double y = toY(tick);
            context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            // a format coarser than the ticks (N0 for steps of 0.2) would repeat labels: show each once
            string text = tick.ToString(this.AxisFormat, CultureInfo.CurrentCulture);
            if (text != previous)
            {
                FormattedText label = this.MakeText(text);
                context.DrawText(label, new Point(plot.Left - LabelGap - label.Width, y - label.Height / 2));
                previous = text;
            }
        }
        if (scale.Min < 0 && scale.Max > 0)
        {
            double zero = toY(0);
            context.DrawLine(new Pen(this.TextBrush, 1), new Point(plot.Left, zero), new Point(plot.Right, zero));
        }
    }

    /// <summary>
    /// Draws <paramref name="labels"/> (text and center x) from <paramref name="top"/>, kept between
    /// <paramref name="left"/> and <paramref name="right"/>, skipping any that would overlap the previous one drawn.
    /// </summary>
    protected void DrawColumnLabels(DrawingContext context, IEnumerable<(string Text, double X)> labels, double top, double left, double right)
    {
        double previousRight = double.NegativeInfinity;
        double spacing = (this.FontSize > 0 ? this.FontSize : 12) / 2;
        foreach ((string text, double x) in labels)
        {
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }
            FormattedText label = this.MakeText(text);
            double start = Math.Clamp(x - label.Width / 2, left, Math.Max(left, right - label.Width));
            if (start < previousRight + spacing)
            {
                continue;
            }
            context.DrawText(label, new Point(start, top));
            previousRight = start + label.Width;
        }
    }

    /// <summary>
    /// Lays out a legend (a swatch and name per entry) in rows from <paramref name="origin"/>, wrapping at
    /// <paramref name="maxWidth"/>.
    /// </summary>
    protected List<LegendItem> LayoutLegend(IReadOnlyList<(string Name, Color Color, bool Selected)> entries, Point origin, double maxWidth)
    {
        List<LegendItem> items = [];
        double x = origin.X;
        double y = origin.Y;
        double rowHeight = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            (string name, Color color, bool selected) = entries[i];
            FormattedText label = this.MakeText(name, null, selected ? FontWeight.Bold : FontWeight.Normal);
            double width = 12 + 4 + label.Width;
            double height = Math.Max(12, label.Height);
            if (x > origin.X && x + width > origin.X + maxWidth)
            {
                x = origin.X;
                y += rowHeight + 2;
                rowHeight = 0;
            }
            items.Add(new LegendItem(new Rect(x, y, width, height), label, color, i));
            x += width + 12;
            rowHeight = Math.Max(rowHeight, height);
        }
        return items;
    }

    /// <summary>The height of a legend laid out by <see cref="LayoutLegend"/>.</summary>
    protected static double LegendHeight(List<LegendItem> items, Point origin)
        => items.Count == 0 ? 0 : items.Max(i => i.Bounds.Bottom) - origin.Y;

    /// <summary>Draws a legend laid out by <see cref="LayoutLegend"/>.</summary>
    protected static void DrawLegend(DrawingContext context, List<LegendItem> items)
    {
        foreach (LegendItem item in items)
        {
            Rect b = item.Bounds;
            context.DrawRectangle(new SolidColorBrush(item.Color), new Pen(new SolidColorBrush(ChartColors.Darken(item.Color, 0.25)), 1),
                new Rect(b.X, b.Y + (b.Height - 12) / 2, 12, 12));
            context.DrawText(item.Label, new Point(b.X + 16, b.Y + (b.Height - item.Label.Height) / 2));
        }
    }

    /// <summary>The default tooltip: the series name (when several), the label and the amount.</summary>
    protected virtual object? DefaultToolTip(ChartDataValue value)
    {
        string text = value.Label + "\n" + value.Value.ToString(this.AxisFormat, CultureInfo.CurrentCulture);
        if (this.Data?.Series.Count > 1 && !string.IsNullOrEmpty(value.Series?.DisplayName))
        {
            text = value.Series!.DisplayName + "\n" + text;
        }
        return text;
    }

    /// <summary>A click that is not on a value (on a legend, say); returns whether it was handled.</summary>
    protected virtual bool OnBackgroundClicked(Point point) => false;

    /// <inheritdoc />
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        this.SetHovered(this.HitTestValue(e.GetPosition(this)));
    }

    /// <inheritdoc />
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        this.SetHovered(null);
    }

    /// <inheritdoc />
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }
        Point point = e.GetPosition(this);
        if (this.HitTestValue(point) is ChartDataValue value)
        {
            this.ValueClicked?.Invoke(this, value);
        }
        else if (this.OnBackgroundClicked(point))
        {
            this.InvalidateVisual();
        }
    }

    private void SetHovered(ChartDataValue? value)
    {
        if (value == this.hovered)
        {
            return;
        }
        this.hovered = value;
        object? tip = value == null ? null : this.ToolTipGenerator != null ? this.ToolTipGenerator(value) : this.DefaultToolTip(value);
        ToolTip.SetTip(this, tip);
        ToolTip.SetIsOpen(this, tip != null);
        this.ValueHovered?.Invoke(this, value);
        this.InvalidateVisual();
    }

    /// <summary>A legend entry: where it is, its text and color, and the index of the entry it shows.</summary>
    protected sealed record LegendItem(Rect Bounds, FormattedText Label, Color Color, int Index);
}

/// <summary>
/// A value axis with "nice" ticks (1, 2 or 5 times a power of ten) covering a range that always includes zero, so bars
/// and areas grow from it. Robust to empty, single and equal values.
/// </summary>
public readonly struct AxisScale
{
    private AxisScale(double min, double max, double step)
    {
        this.Min = min;
        this.Max = max;
        this.Step = step;
    }

    /// <summary>The bottom of the axis (zero or below).</summary>
    public double Min { get; }

    /// <summary>The top of the axis (zero or above).</summary>
    public double Max { get; }

    /// <summary>The spacing between ticks.</summary>
    public double Step { get; }

    /// <summary>The scale covering <paramref name="min"/>, <paramref name="max"/> and zero with at most about <paramref name="maxTicks"/> ticks.</summary>
    public static AxisScale Create(double min, double max, int maxTicks = 10)
    {
        if (!double.IsFinite(min))
        {
            min = 0;
        }
        if (!double.IsFinite(max))
        {
            max = 0;
        }
        min = Math.Min(min, 0);
        max = Math.Max(max, 0);
        if (max - min < 1e-12)
        {
            // nothing to scale (no values, or all zero): a unit axis
            max = 1;
        }
        double range = NiceNumber(max - min, false);
        double step = NiceNumber(range / Math.Max(1, maxTicks - 1), true);
        double niceMin = Math.Floor(min / step) * step;
        double niceMax = Math.Ceiling(max / step) * step;
        return new AxisScale(niceMin, niceMax, step);
    }

    /// <summary>The tick values, from <see cref="Min"/> to <see cref="Max"/>.</summary>
    public IEnumerable<double> Ticks()
    {
        int count = (int)Math.Round((this.Max - this.Min) / this.Step);
        for (int i = 0; i <= count; i++)
        {
            // multiplying (not adding) keeps rounding errors from piling up
            double tick = this.Min + i * this.Step;
            yield return Math.Abs(tick) < this.Step * 1e-9 ? 0 : tick;
        }
    }

    private static double NiceNumber(double range, bool round)
    {
        double exponent = Math.Floor(Math.Log10(range));
        double fraction = range / Math.Pow(10, exponent);
        double nice = round
            ? (fraction < 1.5 ? 1 : fraction < 3 ? 2 : fraction < 7 ? 5 : 10)
            : (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10);
        return nice * Math.Pow(10, exponent);
    }
}
