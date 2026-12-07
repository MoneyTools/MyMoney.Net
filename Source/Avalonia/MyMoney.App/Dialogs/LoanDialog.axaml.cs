using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using Walkabout.StockQuotes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// A loan account's properties: name, reference number, description, the categories its principal and interest are
/// paid in, currency, web site and whether it is closed. Ported from the WPF LoanDialog: OK applies them to the account
/// (and makes it a loan account).
/// </summary>
public partial class LoanDialog : Window
{
    private readonly MoneyData? money;
    private readonly Account? account;
    private bool saved;

    /// <summary>Required by the XAML loader.</summary>
    public LoanDialog()
    {
        this.InitializeComponent();
    }

    private LoanDialog(MoneyData money, Account account)
        : this()
    {
        this.money = money;
        this.account = account;
        this.Title = string.IsNullOrEmpty(account.Name) ? "New loan" : $"Loan: {account.Name}";
        List<string> categories = money.Categories.SortedCategories.Where(c => !c.IsDeleted).Select(c => c.GetFullName()).ToList();
        this.LoanPrincipalCategoryBox.ItemsSource = categories;
        this.LoanInterestCategoryBox.ItemsSource = categories;
        this.LoanCurrencyBox.ItemsSource = Enum.GetNames<CurrencyCode>().Order(StringComparer.Ordinal).ToList();

        this.LoanNameBox.Text = account.Name ?? string.Empty;
        this.LoanReferenceBox.Text = account.AccountId ?? string.Empty;
        this.LoanDescriptionBox.Text = account.Description ?? string.Empty;
        this.LoanPrincipalCategoryBox.Text = account.CategoryForPrincipal?.GetFullName() ?? string.Empty;
        this.LoanInterestCategoryBox.Text = account.CategoryForInterest?.GetFullName() ?? string.Empty;
        this.LoanCurrencyBox.SelectedItem = string.IsNullOrEmpty(account.Currency) ? null : account.Currency;
        this.LoanWebSiteBox.Text = account.WebSite ?? string.Empty;
        this.LoanClosedBox.IsChecked = account.IsClosed;
        this.Opened += (_, _) => this.LoanNameBox.Focus();
    }

    /// <summary>
    /// Shows the properties of the loan account <paramref name="account"/>; returns true when they were changed (OK).
    /// For a new loan, pass a new account and add it to the file when this returns true.
    /// </summary>
    public static async Task<bool> EditAsync(MoneyData money, Account account)
    {
        LoanDialog dialog = new LoanDialog(money, account);
        await Modal.ShowAsync(dialog);
        return dialog.saved;
    }

    private void ShowError(string message)
    {
        this.LoanErrorText.Text = message;
        this.LoanErrorText.IsVisible = true;
    }

    /// <summary>The category typed in <paramref name="box"/>: null when empty; false when no category has that name.</summary>
    private bool TryGetCategory(AutoCompleteBox box, string label, out Category? category)
    {
        string name = box.Text?.Trim() ?? string.Empty;
        category = name.Length == 0 ? null : this.money!.Categories.FindCategory(name);
        if (name.Length > 0 && (category == null || category.IsDeleted))
        {
            this.ShowError($"There is no category named \"{name}\" for the {label}: pick one from the list, or leave it empty.");
            return false;
        }
        return true;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.account == null)
        {
            return;
        }
        string name = this.LoanNameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            this.ShowError("Type a name for the loan.");
            return;
        }
        if (!this.TryGetCategory(this.LoanPrincipalCategoryBox, "principal", out Category? principal)
            || !this.TryGetCategory(this.LoanInterestCategoryBox, "interest", out Category? interest))
        {
            return;
        }
        Account a = this.account;
        a.Name = name;
        a.AccountId = this.LoanReferenceBox.Text?.Trim() ?? string.Empty;
        a.Description = this.LoanDescriptionBox.Text ?? string.Empty;
        a.Type = AccountType.Loan;
        a.CategoryForPrincipal = principal;
        a.CategoryForInterest = interest;
        if (this.LoanCurrencyBox.SelectedItem is string currency)
        {
            a.Currency = currency;
        }
        a.WebSite = this.LoanWebSiteBox.Text?.Trim() ?? string.Empty;
        a.IsClosed = this.LoanClosedBox.IsChecked == true;
        this.saved = true;
        this.Close();
    }

    private async void OnWebSiteClick(object? sender, RoutedEventArgs e)
    {
        string url = this.LoanWebSiteBox.Text?.Trim() ?? string.Empty;
        if (url.Length == 0)
        {
            this.ShowError("You must supply the web site address.");
            return;
        }
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            url = "http://" + url;
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            this.ShowError($"Invalid web site: \"{this.LoanWebSiteBox.Text}\"");
            return;
        }
        if (TopLevel.GetTopLevel(this) is TopLevel top && !await top.Launcher.LaunchUriAsync(uri))
        {
            this.ShowError("Could not start the web browser.");
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
