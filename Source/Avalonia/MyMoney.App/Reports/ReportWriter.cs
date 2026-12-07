using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace MyMoney.App.Reports;

/// <summary>
/// Builds a report as Avalonia controls. It follows the WPF app's IReportWriter (headings, tables of rows and cells,
/// nested tables, expandable row groups), so reports port over call for call, with Avalonia types in place of WPF ones.
/// </summary>
public sealed class ReportWriter
{
    private readonly StackPanel root = new StackPanel { Margin = new Thickness(16, 8), Spacing = 2 };
    private readonly Stack<TableState> nested = new Stack<TableState>();
    private readonly List<ToggleButton> expanders = [];
    private TableState? current;
    private ToggleButton? expander;
    private List<RowState>? groupedRows;
    private bool firstExpandableRow;

    /// <summary>The report so far.</summary>
    public Control Content => this.root;

    /// <summary>Whether the report has expandable row groups.</summary>
    public bool CanExpandCollapse => this.expanders.Count > 0;

    /// <summary>Text for each heading, sub heading and paragraph written outside tables, in order (handy for tests).</summary>
    public List<string> Lines { get; } = [];

    /// <summary>The style class of links: the theme's HyperlinkForeground (App.axaml).</summary>
    public const string LinkClass = "link";

    /// <summary>Whether <paramref name="text"/> is a link.</summary>
    public static bool IsLink(TextBlock text) => text.Classes.Contains(LinkClass);

    public static IBrush HeaderBrush { get; } = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));

    public static IBrush GrayBrush { get; } = Brushes.Gray;

    public void WriteHeading(string heading)
    {
        this.CloseAllTables();
        this.Lines.Add(heading);
        this.root.Children.Add(new SelectableTextBlock { Text = heading, FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 4) });
    }

    public void WriteSubHeading(string subHeading)
    {
        this.CloseAllTables();
        this.Lines.Add(subHeading);
        this.root.Children.Add(new SelectableTextBlock { Text = subHeading, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 14, 0, 4) });
    }

    public void StartTable()
    {
        Grid grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2) };
        if (this.current != null)
        {
            // a table inside a cell of the current table
            if (this.current.Row == null)
            {
                this.StartRow();
            }
            if (this.current.Cell == null)
            {
                this.StartCell();
            }
            this.current.Cell!.VerticalAlignment = VerticalAlignment.Top; // a table beside a chart starts at the top
            this.current.Cell.Children.Add(grid);
            this.nested.Push(this.current);
        }
        else
        {
            this.root.Children.Add(grid);
        }
        this.current = new TableState(grid);
    }

    public void StartColumnDefinitions()
    {
    }

    /// <summary>Adds a column: <paramref name="width"/> is "Auto", "*" (or "2*"...) or a number of pixels.</summary>
    public void WriteColumnDefinition(string width, double minWidth, double maxWidth)
    {
        if (this.current == null)
        {
            this.StartTable();
        }
        GridLength length;
        if (string.Equals(width, "auto", StringComparison.OrdinalIgnoreCase))
        {
            length = GridLength.Auto;
        }
        else if (width.EndsWith('*'))
        {
            length = new GridLength(width.Length == 1 ? 1 : double.Parse(width[..^1], CultureInfo.InvariantCulture), GridUnitType.Star);
        }
        else
        {
            length = new GridLength(double.Parse(width, CultureInfo.InvariantCulture));
        }
        this.current!.Grid.ColumnDefinitions.Add(new ColumnDefinition(length)
        {
            MinWidth = minWidth,
            MaxWidth = double.IsFinite(maxWidth) && maxWidth < 1e6 ? maxWidth : double.PositiveInfinity,
        });
    }

    public void EndColumnDefinitions()
    {
    }

    public void StartHeaderRow()
    {
        this.StartRow();
        this.AddRowBackground(HeaderBrush, null);
        this.current!.Row!.Weight = FontWeight.SemiBold;
    }

    public void EndHeaderRow() => this.EndRow();

    public void StartFooterRow()
    {
        this.StartRow();
        this.AddRowBackground(null, Brushes.Gray);
        this.current!.Row!.Weight = FontWeight.SemiBold;
    }

    public void EndFooterRow() => this.EndRow();

    public void StartRow()
    {
        if (this.current == null)
        {
            this.StartTable();
        }
        TableState table = this.current!;
        table.Grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        table.Row = new RowState(table.Grid.RowDefinitions.Count - 1);
        table.Column = 0;
        table.Cell = null;

        if (this.groupedRows != null)
        {
            // rows in an expandable group: the first carries the expander, the others an empty first cell
            this.StartCell();
            if (this.firstExpandableRow)
            {
                this.firstExpandableRow = false;
                this.WriteElement(this.expander!);
            }
            else
            {
                this.groupedRows.Add(table.Row);
            }
            this.EndCell();
        }
    }

    public void EndRow()
    {
        if (this.current != null)
        {
            this.current.Cell = null;
            this.current.Row = null;
        }
    }

    public void StartCell() => this.StartCell(1, 1);

    public void StartCell(int rowSpan, int colSpan)
    {
        if (this.current?.Row == null)
        {
            this.StartRow();
        }
        TableState table = this.current!;
        StackPanel cell = new StackPanel { Margin = new Thickness(4, 1), VerticalAlignment = VerticalAlignment.Center };
        if (table.Row!.Weight is FontWeight weight)
        {
            cell.SetValue(TextElement.FontWeightProperty, weight);
        }
        Grid.SetRow(cell, table.Row.Index);
        Grid.SetColumn(cell, table.Column);
        Grid.SetRowSpan(cell, rowSpan);
        Grid.SetColumnSpan(cell, colSpan);
        table.Column += colSpan;
        table.Grid.Children.Add(cell);
        table.Row.Controls.Add(cell);
        table.Cell = cell;
    }

    public void EndCell()
    {
        if (this.current != null)
        {
            this.current.Cell = null;
        }
    }

    public void EndTable()
    {
        if (this.current == null)
        {
            return;
        }
        this.current = this.nested.Count > 0 ? this.nested.Pop() : null;
    }

    public void WriteParagraph(string text) => this.WriteParagraph(text, FontStyle.Normal, FontWeight.Normal, null);

    public void WriteParagraph(string text, FontStyle style, FontWeight weight, IBrush? foreground)
        => this.Add(this.MakeText(text, style, weight, foreground), text);

    /// <summary>Writes <paramref name="text"/> as a link that runs <paramref name="click"/>.</summary>
    public void WriteHyperlink(string text, FontStyle style, FontWeight weight, Action click)
    {
        // a plain TextBlock: a selectable one would take the pointer for selecting
        TextBlock link = new TextBlock { Text = text, FontStyle = style, FontWeight = weight, Background = Brushes.Transparent, Classes = { LinkClass } };
        link.Cursor = new Cursor(StandardCursorType.Hand);
        link.PointerEntered += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.PointerExited += (_, _) => link.TextDecorations = null;
        link.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                click();
            }
        };
        this.Add(link, text);
    }

    public void WriteNumber(string number) => this.WriteNumber(number, FontStyle.Normal, FontWeight.Normal, null);

    public void WriteNumber(string number, FontStyle style, FontWeight weight, IBrush? foreground)
    {
        TextBlock text = this.MakeText(number, style, weight, foreground);
        text.HorizontalAlignment = HorizontalAlignment.Right;
        text.TextAlignment = TextAlignment.Right;
        this.Add(text, number);
    }

    /// <summary>Plugs in any control: a chart, a swatch...</summary>
    public void WriteElement(Control element) => this.Add(element, null);

    /// <summary>The next row gets an expander that shows and hides the rows written until <see cref="EndExpandableRowGroup"/>.</summary>
    public void StartExpandableRowGroup()
    {
        this.expander = new ToggleButton
        {
            Content = "▸",
            Padding = new Thickness(4, 0),
            MinWidth = 0,
            MinHeight = 0,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        this.expanders.Add(this.expander);
        this.groupedRows = [];
        this.firstExpandableRow = true;
    }

    public void EndExpandableRowGroup()
    {
        if (this.expander == null || this.groupedRows == null)
        {
            return;
        }
        ToggleButton button = this.expander;
        List<RowState> rows = this.groupedRows;
        void Apply()
        {
            bool open = button.IsChecked == true;
            button.Content = open ? "▾" : "▸";
            foreach (RowState row in rows)
            {
                foreach (Control control in row.Controls)
                {
                    control.IsVisible = open;
                }
            }
        }
        button.IsCheckedChanged += (_, _) => Apply();
        Apply(); // start out collapsed
        this.expander = null;
        this.groupedRows = null;
        this.firstExpandableRow = false;
    }

    public void ExpandAll()
    {
        foreach (ToggleButton button in this.expanders)
        {
            button.IsChecked = true;
        }
    }

    public void CollapseAll()
    {
        foreach (ToggleButton button in this.expanders)
        {
            button.IsChecked = false;
        }
    }

    /// <summary>
    /// Writes the report as CSV: each heading or paragraph on a line of its own, each table row as a line of cells
    /// (collapsed rows included; a table nested in a cell follows its row). Charts and swatches are left out.
    /// </summary>
    public void WriteCsv(System.IO.TextWriter output)
    {
        foreach (Control child in this.root.Children)
        {
            if (child is Grid grid)
            {
                WriteCsv(output, grid);
            }
            else if (child is TextBlock text && !string.IsNullOrEmpty(text.Text))
            {
                output.WriteLine(Csv(text.Text));
            }
        }
    }

    private static void WriteCsv(System.IO.TextWriter output, Grid grid)
    {
        // cells are the StackPanels the writer adds (row backgrounds are Borders)
        foreach (IGrouping<int, StackPanel> row in grid.Children.OfType<StackPanel>().GroupBy(Grid.GetRow).OrderBy(g => g.Key))
        {
            List<string> fields = [];
            List<Grid> nestedTables = [];
            foreach (StackPanel cell in row.OrderBy(Grid.GetColumn))
            {
                while (fields.Count < Grid.GetColumn(cell))
                {
                    fields.Add(string.Empty);
                }
                nestedTables.AddRange(cell.Children.OfType<Grid>());
                fields.Add(string.Join(" ", cell.Children.OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t))));
                for (int span = 1; span < Grid.GetColumnSpan(cell); span++)
                {
                    fields.Add(string.Empty);
                }
            }
            while (fields.Count > 0 && fields[^1].Length == 0)
            {
                fields.RemoveAt(fields.Count - 1);
            }
            if (fields.Count > 0)
            {
                output.WriteLine(string.Join(",", fields.Select(Csv)));
            }
            foreach (Grid nested in nestedTables)
            {
                WriteCsv(output, nested);
            }
        }
    }

    private static string Csv(string? field)
    {
        field ??= string.Empty;
        return field.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;
    }

    private SelectableTextBlock MakeText(string text, FontStyle style, FontWeight weight, IBrush? foreground)
    {
        SelectableTextBlock block = new SelectableTextBlock { Text = text, FontStyle = style, TextWrapping = TextWrapping.NoWrap };
        if (weight != FontWeight.Normal)
        {
            block.FontWeight = weight;
        }
        if (foreground != null)
        {
            block.Foreground = foreground;
        }
        return block;
    }

    private void Add(Control control, string? text)
    {
        if (this.current?.Cell is StackPanel cell)
        {
            cell.Children.Add(control);
        }
        else
        {
            this.CloseAllTables();
            if (text != null)
            {
                this.Lines.Add(text);
            }
            this.root.Children.Add(control);
        }
    }

    /// <summary>A header or footer row's background (or top rule), behind its cells.</summary>
    private void AddRowBackground(IBrush? fill, IBrush? rule)
    {
        TableState table = this.current!;
        Border background = new Border
        {
            Background = fill,
            BorderBrush = rule,
            BorderThickness = rule == null ? default : new Thickness(0, 1, 0, 0),
        };
        Grid.SetRow(background, table.Row!.Index);
        Grid.SetColumnSpan(background, Math.Max(1, table.Grid.ColumnDefinitions.Count));
        table.Grid.Children.Add(background);
        table.Row.Controls.Add(background);
    }

    private void CloseAllTables()
    {
        this.nested.Clear();
        this.current = null;
    }

    private sealed class TableState(Grid grid)
    {
        public Grid Grid { get; } = grid;
        public RowState? Row { get; set; }
        public StackPanel? Cell { get; set; }
        public int Column { get; set; }
    }

    private sealed class RowState(int index)
    {
        public int Index { get; } = index;
        public List<Control> Controls { get; } = [];
        public FontWeight? Weight { get; set; }
    }
}
