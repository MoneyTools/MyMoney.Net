using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MyMoney.App.Dialogs;

/// <summary>Asks for a date, ported from the WPF PickDateDialog (Set Tax Date uses it).</summary>
public partial class PickDateDialog : Window
{
    private bool ok;

    public PickDateDialog()
    {
        this.InitializeComponent();
    }

    /// <summary>
    /// Asks for a date under <paramref name="title"/>, starting at <paramref name="date"/>.
    /// Returns whether OK was clicked, and the date (null if the user cleared it).
    /// </summary>
    public static async Task<(bool Ok, DateTime? Date)> PickAsync(string title, string prompt, DateTime date)
    {
        PickDateDialog dialog = new PickDateDialog { Title = title };
        dialog.PromptText.Text = prompt;
        dialog.DateBox.SelectedDate = date;
        await Modal.ShowAsync(dialog);
        return (dialog.ok, dialog.DateBox.SelectedDate);
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        this.ok = true;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
