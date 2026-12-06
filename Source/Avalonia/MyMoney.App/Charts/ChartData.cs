using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Avalonia.Media;

namespace MyMoney.App.Charts;

/// <summary>
/// The data of a <see cref="BarChart"/> or <see cref="AreaChart"/>: one or more series of values. Ported from the WPF
/// app's ChartData. Series are aligned by index: the values at the same index of each series belong to the same column
/// (bar chart) or point in time (area chart), and the first series' labels name them.
/// </summary>
public sealed class ChartData
{
    /// <summary>A title for the data (used by <see cref="ToCsv"/> callers, not drawn).</summary>
    public string? Title { get; set; }

    /// <summary>The series, drawn in order (a stacked bar or area stacks them bottom up).</summary>
    public IList<ChartDataSeries> Series { get; } = new List<ChartDataSeries>();

    /// <summary>Adds <paramref name="series"/> at the end and returns it.</summary>
    public ChartDataSeries AddSeries(ChartDataSeries series) => this.InsertSeries(this.Series.Count, series);

    /// <summary>Inserts <paramref name="series"/> at <paramref name="index"/> (or at the end) and returns it.</summary>
    public ChartDataSeries InsertSeries(int index, ChartDataSeries series)
    {
        if (index >= this.Series.Count)
        {
            this.Series.Add(series);
        }
        else
        {
            this.Series.Insert(Math.Max(0, index), series);
        }
        return series;
    }

    /// <summary>The number of columns: the length of the longest series.</summary>
    public int ColumnCount => this.Series.Count == 0 ? 0 : this.Series.Max(s => s.Values.Count);

    /// <summary>The label of column <paramref name="index"/>: the first label found at that index.</summary>
    public string GetColumnLabel(int index)
    {
        foreach (ChartDataSeries series in this.Series)
        {
            if (index < series.Values.Count && !string.IsNullOrEmpty(series.Values[index].Label))
            {
                return series.Values[index].Label;
            }
        }
        return string.Empty;
    }

    /// <summary>Whether column <paramref name="index"/> is hidden: a column is hidden when any series hides its value there.</summary>
    public bool IsColumnHidden(int index)
        => this.Series.Any(s => index < s.Values.Count && s.Values[index].Hidden);

    /// <summary>
    /// The data as CSV: a "Label" column then one column per series (replaces the WPF ChartData.Export, which opened a
    /// temporary file).
    /// </summary>
    public string ToCsv()
    {
        StringBuilder csv = new StringBuilder();
        csv.Append("Label");
        foreach (ChartDataSeries series in this.Series)
        {
            csv.Append(',').Append(Quote(series.DisplayName));
        }
        csv.AppendLine();
        for (int i = 0, n = this.ColumnCount; i < n; i++)
        {
            csv.Append(Quote(this.GetColumnLabel(i)));
            foreach (ChartDataSeries series in this.Series)
            {
                csv.Append(',');
                if (i < series.Values.Count)
                {
                    csv.Append(series.Values[i].Value.ToString(CultureInfo.InvariantCulture));
                }
            }
            csv.AppendLine();
        }
        return csv.ToString();
    }

    private static string Quote(string text)
        => text.IndexOfAny([',', '"', '\n']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
}

/// <summary>A named series of values (one color per series, unless a value has its own).</summary>
public sealed class ChartDataSeries
{
    /// <summary>Creates an empty series.</summary>
    public ChartDataSeries()
    {
    }

    /// <summary>Creates an empty series named <paramref name="name"/>.</summary>
    public ChartDataSeries(string name)
    {
        this.Name = name;
    }

    /// <summary>The series name (shown in legends and tooltips).</summary>
    public string? Name { get; set; }

    /// <summary>A caption for the column labels axis ("Age", "Year"...).</summary>
    public string? XAxisLabel { get; set; }

    /// <summary>The values, one per column.</summary>
    public IList<ChartDataValue> Values { get; } = new List<ChartDataValue>();

    /// <summary>An optional category, whose name and color the series takes when it has none of its own.</summary>
    public ChartCategory? Category { get; set; }

    /// <summary>The series color, for values without one. When neither has one the chart picks a palette color.</summary>
    public Color? Color { get; set; }

    /// <summary>Anything the caller wants to keep with the series.</summary>
    public object? UserData { get; set; }

    /// <summary>Whether the values are drawn negated (an expense series drawn below the axis, say).</summary>
    public bool Flipped { get; set; }

    /// <summary>The name shown for the series: its <see cref="Name"/>, else its category's name.</summary>
    public string DisplayName => this.Name ?? this.Category?.Name ?? string.Empty;

    /// <summary>Adds <paramref name="value"/> to the series (and sets its <see cref="ChartDataValue.Series"/>).</summary>
    public void Add(ChartDataValue value)
    {
        value.Series = this;
        this.Values.Add(value);
    }
}

/// <summary>One value of a series: a bar segment, a point of an area.</summary>
public sealed class ChartDataValue
{
    /// <summary>Creates an empty value.</summary>
    public ChartDataValue()
    {
    }

    /// <summary>Creates a value with a label, an amount and user data.</summary>
    public ChartDataValue(string label, double value, object? userData = null)
    {
        this.Label = label;
        this.Value = value;
        this.UserData = userData;
    }

    /// <summary>The series the value belongs to (set by <see cref="ChartDataSeries.Add"/>).</summary>
    public ChartDataSeries? Series { get; set; }

    /// <summary>The amount.</summary>
    public double Value { get; set; }

    /// <summary>The column label (the first series' labels label the axis).</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The value's own color, or null for the series color.</summary>
    public Color? Color { get; set; }

    /// <summary>Whether the value (and its whole column) is left out.</summary>
    public bool Hidden { get; set; }

    /// <summary>
    /// When the value happened. An <see cref="AreaChart"/> spaces its points by date when every value has one, and by
    /// index otherwise.
    /// </summary>
    public DateTime? Date { get; set; }

    /// <summary>Anything the caller wants back from a click or tooltip.</summary>
    public object? UserData { get; set; }
}

/// <summary>A named color a series can belong to (the WPF ChartCategory, with an Avalonia color).</summary>
public sealed class ChartCategory
{
    /// <summary>Creates an empty category.</summary>
    public ChartCategory()
    {
    }

    /// <summary>Creates a category named <paramref name="name"/> with color <paramref name="color"/>.</summary>
    public ChartCategory(string name, Color color)
    {
        this.Name = name;
        this.Color = color;
    }

    /// <summary>The category name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The category color.</summary>
    public Color Color { get; set; }
}

/// <summary>The default colors of series that have none.</summary>
public static class ChartColors
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x2E, 0x7D, 0xB5),
        Color.FromRgb(0xE0, 0x8A, 0x2E),
        Color.FromRgb(0x3A, 0x9A, 0x5B),
        Color.FromRgb(0xC2, 0x45, 0x4A),
        Color.FromRgb(0x8A, 0x66, 0xB8),
        Color.FromRgb(0x96, 0x6B, 0x4E),
        Color.FromRgb(0xD0, 0x6F, 0xB0),
        Color.FromRgb(0x7A, 0x7A, 0x7A),
        Color.FromRgb(0xB5, 0xB0, 0x2E),
        Color.FromRgb(0x2E, 0xB0, 0xB8),
    ];

    /// <summary>Palette color number <paramref name="index"/> (wrapping around).</summary>
    public static Color GetColor(int index) => Palette[((index % Palette.Length) + Palette.Length) % Palette.Length];

    /// <summary>The color a series is drawn with: its own, else its category's, else its first value's, else the palette's.</summary>
    public static Color GetColor(ChartDataSeries series, int seriesIndex)
        => series.Color ?? series.Category?.Color ?? series.Values.FirstOrDefault(v => v.Color.HasValue)?.Color ?? GetColor(seriesIndex);

    /// <summary><paramref name="color"/> darkened by <paramref name="amount"/> (0 to 1), for outlines.</summary>
    public static Color Darken(Color color, double amount)
    {
        double f = 1 - Math.Clamp(amount, 0, 1);
        return Color.FromArgb(color.A, (byte)(color.R * f), (byte)(color.G * f), (byte)(color.B * f));
    }
}
