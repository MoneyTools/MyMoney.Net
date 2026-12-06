using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>Payee ↔ name, accepting only payees that exist (as the WPF aliases combo box does).</summary>
public sealed class PayeeNameConverter : IValueConverter
{
    /// <summary>The open file, whose payees names are looked up in.</summary>
    public MoneyData? Money { get; set; }

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value as Payee)?.Name ?? string.Empty;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string name = (value as string)?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return null;
        }
        return this.Money?.Payees.FindPayee(name, false) is Payee payee
            ? payee
            : new BindingNotification(new ArgumentException($"There is no payee named '{name}'."), BindingErrorType.DataValidationError);
    }
}
