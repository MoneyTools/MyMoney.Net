using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// Picks the category to put on every transaction in a view, ported from the WPF RecategorizeDialog.
/// </summary>
public partial class RecategorizeDialog : Window
{
    private readonly Dictionary<string, Category> categories = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
    private Category? result;

    public RecategorizeDialog()
    {
        this.InitializeComponent();
    }

    private RecategorizeDialog(MoneyData money, Category? from)
        : this()
    {
        foreach (Category c in money.Categories.SortedCategories)
        {
            this.categories.TryAdd(c.GetFullName(), c);
        }
        this.ToCategoryBox.ItemsSource = this.categories.Keys.ToList();
        this.FromCategoryText.Text = from?.GetFullName() ?? string.Empty;
        this.ToCategoryBox.Text = from?.GetFullName() ?? string.Empty;
        this.Opened += (_, _) => this.ToCategoryBox.Focus();
    }

    /// <summary>Asks for the category replacing <paramref name="from"/>; null if cancelled.</summary>
    public static async Task<Category?> PickAsync(MoneyData money, Category? from)
    {
        RecategorizeDialog dialog = new RecategorizeDialog(money, from);
        await Modal.ShowAsync(dialog);
        return dialog.result;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        string name = this.ToCategoryBox.Text?.Trim() ?? string.Empty;
        if (!this.categories.TryGetValue(name, out Category? category))
        {
            this.RecategorizeErrorText.Text = name.Length == 0 ? "Pick a category." : $"'{name}' is not a category: pick one from the list.";
            this.RecategorizeErrorText.IsVisible = true;
            return;
        }
        this.result = category;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
