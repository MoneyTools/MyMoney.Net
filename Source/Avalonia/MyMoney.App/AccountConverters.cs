using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>
/// The country flag of an account's currency (else the file's display currency), from WPF's <c>Icons/Flags</c>, as
/// the WPF accounts list shows when the file's settings show currencies. Null when there is no flag for it.
/// </summary>
public sealed class CurrencyFlagConverter : IValueConverter
{
    public static CurrencyFlagConverter Instance { get; } = new();

    private static readonly Dictionary<string, Bitmap?> Flags = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Account account)
        {
            return null;
        }
        Currency? currency = account.GetCurrency() ?? (account.Parent?.Parent as MoneyData)?.Currencies.DefaultCurrency;
        return currency == null ? null : FlagOf(currency.CultureCode);
    }

    /// <summary>The flag of the region of <paramref name="cultureCode"/>, e.g. "en-CA" → ca.png.</summary>
    public static Bitmap? FlagOf(string? cultureCode)
    {
        if (string.IsNullOrEmpty(cultureCode))
        {
            return null;
        }
        if (Flags.TryGetValue(cultureCode, out Bitmap? flag))
        {
            return flag;
        }
        try
        {
            string region = new RegionInfo(cultureCode).TwoLetterISORegionName.ToLowerInvariant();
            Uri uri = new Uri($"avares://MyMoney/Assets/Flags/{region}.png");
            flag = AssetLoader.Exists(uri) ? new Bitmap(AssetLoader.Open(uri)) : null;
        }
        catch (ArgumentException)
        {
            flag = null; // a neutral culture, or one .NET doesn't know
        }
        Flags[cultureCode] = flag;
        return flag;
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True for an amount below zero: WPF shows those in its negative currency brush.</summary>
public sealed class IsNegativeConverter : IValueConverter
{
    public static IsNegativeConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is decimal d && d < 0;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
