using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>
/// Shows a <see cref="Category"/> as its full name ("Food:Groceries") and turns typed text back into an existing
/// category. Empty text clears the category; a name that matches no category is refused with an error.
/// </summary>
public sealed class CategoryNameConverter : IValueConverter
{
    /// <summary>The open file, whose categories typed names are looked up in.</summary>
    public MoneyData? Money { get; set; }

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Category category ? category.Name : string.Empty;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string name = (value as string)?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return null;
        }
        Category? category = this.Money?.Categories.FindCategory(name);
        if (category == null || category.IsDeleted)
        {
            return new BindingNotification(new ArgumentException($"There is no category named \"{name}\"."), BindingErrorType.DataValidationError);
        }
        return category;
    }
}
