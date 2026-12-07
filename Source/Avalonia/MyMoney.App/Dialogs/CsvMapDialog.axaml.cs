using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Walkabout.Dialogs;
using Walkabout.Importers;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace MyMoney.App.Dialogs;

/// <summary>
/// Which transaction field each column of a CSV file goes into, and whether to negate amounts. Ported from the WPF
/// CsvImportDialog; the core's CSV importer asks for it through <see cref="CsvImportDialog.Handler"/>.
/// </summary>
public partial class CsvMapDialog : Window
{
    private readonly List<(CsvFieldMap Map, ComboBox Box)> rows = [];
    private readonly string[] fields = [];
    private CsvMap map = new CsvMap();
    private CsvMap? result;

    /// <summary>Required by the XAML loader.</summary>
    public CsvMapDialog()
    {
        this.InitializeComponent();
    }

    private CsvMapDialog(CsvMapRequest request)
        : this()
    {
        this.fields = request.Fields;
        CsvMap map = request.Map;
        map.Fields ??= request.Headers?.Select(h => new CsvFieldMap { Header = h }).ToList() ?? [];
        this.NegateBox.IsChecked = map.Negate;
        List<string> choices = [string.Empty, .. request.Fields];
        int row = 0;
        foreach (CsvFieldMap field in map.Fields)
        {
            this.FieldRows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            TextBlock header = new TextBlock { Text = field.Header, VerticalAlignment = VerticalAlignment.Center };
            ComboBox box = new ComboBox
            {
                Name = "FieldCombo" + row,
                ItemsSource = choices,
                SelectedItem = choices.Contains(field.Field ?? string.Empty) ? field.Field ?? string.Empty : string.Empty,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinWidth = 140,
            };
            Grid.SetRow(header, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            this.FieldRows.Children.Add(header);
            this.FieldRows.Children.Add(box);
            this.rows.Add((field, box));
            row++;
        }
        this.map = map;
    }

    /// <summary>The column headers listed, in order.</summary>
    public IReadOnlyList<string> Headers => this.rows.Select(r => r.Map.Header).ToList();

    /// <summary>Sets the field of the column headed <paramref name="header"/> (for tests and keyboard users alike).</summary>
    public void SetField(string header, string? field) =>
        this.rows.First(r => r.Map.Header == header).Box.SelectedItem = field ?? string.Empty;

    /// <summary>Shows the dialog; returns the mapping, or null when cancelled.</summary>
    public static async Task<CsvMap?> ShowAsync(CsvMapRequest request)
    {
        CsvMapDialog dialog = new CsvMapDialog(request);
        await Modal.ShowAsync(dialog);
        return dialog.result;
    }

    /// <summary><see cref="CsvImportDialog.Handler"/> for the core, which needs the answer right away.</summary>
    public static CsvMap? Show(CsvMapRequest request) => Modal.Wait(() => ShowAsync(request));

    private void ShowError(string message)
    {
        this.CsvMapErrorText.Text = message;
        this.CsvMapErrorText.IsVisible = true;
    }

    private async void OnOkClick(object? sender, RoutedEventArgs e)
    {
        List<string> chosen = this.rows.Select(r => r.Box.SelectedItem as string ?? string.Empty).ToList();
        // as in WPF: a field mapped twice is refused, unmapped fields need a confirmation
        string? twice = chosen.Where(f => f.Length > 0).GroupBy(f => f).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (twice != null)
        {
            this.ShowError($"You have mapped the field '{twice}' twice.");
            return;
        }
        if (chosen.Count(f => f.Length > 0) < this.fields.Length)
        {
            MessageBoxResult answer = await MessageDialog.ShowAsync(new Walkabout.Utilities.MessageRequest(
                "You have not mapped all the fields, are you sure you want to continue?", "Confirm Incomplete Mapping",
                null, MessageBoxButton.YesNo, MessageBoxImage.Question));
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }
        for (int i = 0; i < this.rows.Count; i++)
        {
            this.rows[i].Map.Field = chosen[i].Length == 0 ? null : chosen[i];
        }
        this.map.Negate = this.NegateBox.IsChecked == true;
        this.result = this.map;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
