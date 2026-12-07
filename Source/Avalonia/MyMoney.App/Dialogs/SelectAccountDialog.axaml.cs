using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// Asks which account to import into, offering to add a new one. Ported from the WPF SelectAccountDialog and
/// AccountHelper.PickAccount.
/// </summary>
public partial class SelectAccountDialog : Window
{
    private enum Choice { Cancel, Ok, Add }

    private Choice choice = Choice.Cancel;

    /// <summary>Required by the XAML loader.</summary>
    public SelectAccountDialog()
    {
        this.InitializeComponent();
    }

    /// <summary>Dims closed accounts.</summary>
    public static IValueConverter ClosedOpacity { get; } = new FuncValueConverter<bool, double>(closed => closed ? 0.5 : 1.0);

    /// <summary>
    /// Asks for an account, as WPF's AccountHelper.PickAccount does. <paramref name="template"/>, when given, is the
    /// unknown account found in an imported file: its number is in the title, a new account starts from it, and picking
    /// an existing account with another number adds an alias so the next import finds it. Returns null when cancelled.
    /// </summary>
    public static async Task<Account?> PickAsync(MoneyData money, Account? template, string? prompt)
    {
        SelectAccountDialog dialog = new SelectAccountDialog();
        if (template != null)
        {
            dialog.Title = "Select Account for: " + template.AccountId;
        }
        if (!string.IsNullOrEmpty(prompt))
        {
            dialog.SelectAccountPrompt.Text = prompt;
        }
        // closed accounts go last
        dialog.AccountChoices.ItemsSource = money.Accounts.GetAccounts().OrderBy(a => a.IsClosed).ToList();
        await Modal.ShowAsync(dialog);

        switch (dialog.choice)
        {
            case Choice.Add:
                Account a = template ?? new Account();
                if (await AccountDialog.EditAsync(money, a))
                {
                    money.Accounts.AddAccount(a);
                    return a;
                }
                return null;
            case Choice.Ok when dialog.AccountChoices.SelectedItem is Account picked:
                if (template != null && picked.AccountId != template.AccountId)
                {
                    // remember the choice so the next import doesn't ask again
                    money.AccountAliases.AddAlias(new AccountAlias { AliasType = AliasType.None, Pattern = template.AccountId, AccountId = picked.AccountId });
                }
                return picked;
            default:
                return null;
        }
    }

    /// <summary>
    /// Same as <see cref="PickAsync"/> (or <paramref name="pick"/>, when given), for the core's importers, which need the
    /// answer right away.
    /// </summary>
    public static Account? Pick(MoneyData money, Account? template, string? prompt, Func<MoneyData, Account?, string?, Task<Account?>>? pick = null) =>
        Modal.Wait(() => (pick ?? PickAsync)(money, template, prompt));

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        this.SelectAccountOkButton.IsEnabled = this.AccountChoices.SelectedItem != null;

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (this.AccountChoices.SelectedItem != null)
        {
            this.OnOkClick(sender, e);
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        this.choice = Choice.Ok;
        this.Close();
    }

    private void OnAddClick(object? sender, RoutedEventArgs e)
    {
        this.choice = Choice.Add;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        this.choice = Choice.Cancel;
        this.Close();
    }
}
