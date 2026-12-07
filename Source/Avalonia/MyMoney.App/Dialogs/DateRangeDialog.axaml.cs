using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MyMoney.App.Dialogs;

/// <summary>Asks for a start and end date (the WPF ReportRangeDialog without its interval, as the trend graph's Custom range uses it).</summary>
public partial class DateRangeDialog : Window
{
    private bool ok;

    public DateRangeDialog()
    {
        this.InitializeComponent();
    }

    /// <summary>Asks for a range under <paramref name="title"/>; null when cancelled.</summary>
    public static async Task<(DateTime Start, DateTime End)?> PickAsync(string title, DateTime start, DateTime end)
    {
        DateRangeDialog dialog = new DateRangeDialog { Title = title };
        dialog.StartDateBox.SelectedDate = start;
        dialog.EndDateBox.SelectedDate = end;
        await Modal.ShowAsync(dialog);
        return dialog.ok ? (dialog.StartDateBox.SelectedDate!.Value, dialog.EndDateBox.SelectedDate!.Value) : null;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (this.StartDateBox.SelectedDate is not DateTime start || this.EndDateBox.SelectedDate is not DateTime end || end <= start)
        {
            this.RangeErrorText.IsVisible = true;
            return;
        }
        this.ok = true;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
