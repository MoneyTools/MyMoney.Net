using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>Offers to create a category that was typed but does not exist yet, asking its type.</summary>
public partial class NewCategoryDialog : Window
{
    private readonly MoneyData? money;
    private Category? created;

    /// <summary>Required by the XAML loader and previewer.</summary>
    public NewCategoryDialog() : this(null, string.Empty, CategoryType.Expense) { }

    /// <summary>Creates the dialog for <paramref name="name"/>, with <paramref name="type"/> chosen.</summary>
    public NewCategoryDialog(MoneyData? money, string name, CategoryType type)
    {
        this.InitializeComponent();
        this.money = money;
        this.PromptText.Text = $"There is no category named \"{name}\". Create it?";
        this.NameBox.Text = name;
        this.TypeBox.ItemsSource = new[] { CategoryType.Expense, CategoryType.Income, CategoryType.Savings, CategoryType.Investments };
        this.TypeBox.SelectedItem = type;
    }

    /// <summary>
    /// Asks whether to create <paramref name="name"/>, typed as income when <paramref name="amount"/> is positive.
    /// Returns the new category, or null if the user cancelled.
    /// </summary>
    public static async Task<Category?> AskAsync(MoneyData money, string name, decimal amount)
    {
        NewCategoryDialog dialog = new NewCategoryDialog(money, name, amount > 0 ? CategoryType.Income : CategoryType.Expense);
        await Modal.ShowAsync(dialog);
        return dialog.created;
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        string name = this.NameBox.Text?.Trim() ?? string.Empty;
        if (this.money == null || name.Length == 0 || name.StartsWith('['))
        {
            return; // the core refuses empty names and names starting with '['
        }
        this.created = this.money.Categories.GetOrCreateCategory(name, (CategoryType)(this.TypeBox.SelectedItem ?? CategoryType.Expense));
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
