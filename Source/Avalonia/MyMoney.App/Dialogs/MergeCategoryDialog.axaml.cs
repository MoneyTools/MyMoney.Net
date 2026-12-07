using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MyMoney.App.Selectors;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// Picks the category that takes over a category's transactions, ported from the WPF MergeCategoryDialog
/// (used by Merge and by Delete of a category in use).
/// </summary>
public partial class MergeCategoryDialog : Window
{
    private readonly Dictionary<string, Category> categories = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
    private Category? result;

    public MergeCategoryDialog()
    {
        this.InitializeComponent();
    }

    private MergeCategoryDialog(MoneyData money, Category source, string title)
        : this()
    {
        this.Title = title;
        this.StatusText.Text = $"There are transactions using: {source.Name}";
        foreach (Category c in money.Categories.GetCategories().Where(c => CategoryEdits.Refusal(source, c) == null && c != source))
        {
            this.categories.TryAdd(c.Name, c);
        }
        this.CategoryBox.ItemsSource = this.categories.Keys.ToList();
        this.Opened += (_, _) => this.CategoryBox.Focus();
    }

    /// <summary>Asks which category replaces <paramref name="source"/>; null if cancelled.</summary>
    public static async Task<Category?> PickAsync(MoneyData money, Category source, string title = "Merge Categories")
    {
        MergeCategoryDialog dialog = new MergeCategoryDialog(money, source, title);
        await Modal.ShowAsync(dialog);
        return dialog.result;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        string name = this.CategoryBox.Text?.Trim() ?? string.Empty;
        if (!this.categories.TryGetValue(name, out Category? category))
        {
            this.ErrorText.Text = name.Length == 0 ? "Pick a category." : $"'{name}' is not a category you can merge into: pick one from the list.";
            this.ErrorText.IsVisible = true;
            return;
        }
        this.result = category;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
