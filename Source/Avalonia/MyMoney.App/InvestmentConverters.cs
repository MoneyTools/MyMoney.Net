using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>
/// Shows a <see cref="Security"/> as its symbol (else its name), as the WPF grid does, and turns typed text back into an
/// existing security, matched by symbol first, then by name. Empty text clears it; an unknown one is refused.
/// </summary>
public sealed class SecurityConverter : IValueConverter
{
    /// <summary>The open file, whose securities typed text is looked up in.</summary>
    public MoneyData? Money { get; set; }

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Security security && security != Security.None ? security.ToString() : string.Empty;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string text = (value as string)?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }
        Security? security = this.Money?.Securities.FindSymbol(text, false) ?? this.Money?.Securities.FindSecurity(text, false);
        if (security == null || security.IsDeleted)
        {
            return new BindingNotification(new ArgumentException($"There is no security with the symbol or name \"{text}\"."), BindingErrorType.DataValidationError);
        }
        return security;
    }
}

/// <summary>
/// Shows share counts with up to 4 decimals and refuses negative ones: the core treats negative units as an error in
/// cost basis and capital gains. A holding is reduced with a Sell or Remove of positive units.
/// </summary>
public sealed class UnitsConverter : IValueConverter
{
    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is decimal units && units != 0 ? units.ToString("#,##0.####", culture) : string.Empty;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string text = (value as string)?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return 0m;
        }
        if (!decimal.TryParse(text, NumberStyles.Number, culture, out decimal units))
        {
            return new BindingNotification(new FormatException($"\"{text}\" is not a number."), BindingErrorType.DataValidationError);
        }
        if (units < 0)
        {
            return new BindingNotification(new ArgumentException("Units can't be negative: use Sell or Remove to reduce a holding."), BindingErrorType.DataValidationError);
        }
        return units;
    }
}

/// <summary>Shows an <see cref="InvestmentType"/>, with None shown as blank.</summary>
public sealed class InvestmentTypeConverter : IValueConverter
{
    /// <summary>The choices offered when editing, None first (shown blank).</summary>
    public static IReadOnlyList<InvestmentType> Choices { get; } =
        [InvestmentType.None, InvestmentType.Buy, InvestmentType.Sell, InvestmentType.Add, InvestmentType.Remove, InvestmentType.Dividend];

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is InvestmentType type && type != InvestmentType.None ? type.ToString() : string.Empty;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
