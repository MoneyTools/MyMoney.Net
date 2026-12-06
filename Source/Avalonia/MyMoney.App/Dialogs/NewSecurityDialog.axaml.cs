using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>Offers to create a security that was typed but does not exist yet, asking its symbol, name and type.</summary>
public partial class NewSecurityDialog : Window
{
    private readonly MoneyData? money;
    private Security? created;

    /// <summary>Required by the XAML loader and previewer.</summary>
    public NewSecurityDialog() : this(null, string.Empty) { }

    /// <summary>
    /// Creates the dialog for <paramref name="text"/>: something like "VTI" is taken as a symbol, anything longer or with
    /// spaces as a name.
    /// </summary>
    public NewSecurityDialog(MoneyData? money, string text)
    {
        this.InitializeComponent();
        this.money = money;
        this.PromptText.Text = $"There is no security with the symbol or name \"{text}\". Create it?";
        bool looksLikeSymbol = text.Length is > 0 and <= 6 && text.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-');
        this.SymbolBox.Text = looksLikeSymbol ? text.ToUpperInvariant() : string.Empty;
        this.NameBox.Text = text;
        this.TypeBox.ItemsSource = Enum.GetValues<SecurityType>();
        this.TypeBox.SelectedItem = SecurityType.Equity;
    }

    /// <summary>Asks whether to create <paramref name="text"/>. Returns the new security, or null if the user cancelled.</summary>
    public static async Task<Security?> AskAsync(MoneyData money, string text)
    {
        NewSecurityDialog dialog = new NewSecurityDialog(money, text);
        await Modal.ShowAsync(dialog);
        return dialog.created;
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e)
    {
        string symbol = this.SymbolBox.Text?.Trim() ?? string.Empty;
        string name = this.NameBox.Text?.Trim() ?? string.Empty;
        if (this.money == null || (symbol.Length == 0 && name.Length == 0))
        {
            return;
        }
        Security security = symbol.Length > 0
            ? this.money.Securities.FindSymbol(symbol, true)
            : this.money.Securities.FindSecurity(name, true);
        if (name.Length > 0)
        {
            security.Name = name;
        }
        security.SecurityType = (SecurityType)(this.TypeBox.SelectedItem ?? SecurityType.Equity);
        this.created = security;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
