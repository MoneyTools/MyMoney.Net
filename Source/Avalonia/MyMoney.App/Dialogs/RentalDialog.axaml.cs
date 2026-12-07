using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// A rental building's properties: name, address, description, its two owners and their shares, and the categories its
/// income and expenses (taxes, interest, repairs, maintenance, management) are in. Ported from the WPF RentalDialog:
/// OK applies them to the building.
/// </summary>
public partial class RentalDialog : Window
{
    private readonly MoneyData? money;
    private readonly RentBuilding? building;
    private bool saved;

    /// <summary>Required by the XAML loader.</summary>
    public RentalDialog()
    {
        this.InitializeComponent();
    }

    private RentalDialog(MoneyData money, RentBuilding building)
        : this()
    {
        this.money = money;
        this.building = building;
        List<string> categories = money.Categories.SortedCategories.Where(c => !c.IsDeleted).Select(c => c.GetFullName()).ToList();
        foreach ((AutoCompleteBox box, int id) in this.CategoryBoxes(building))
        {
            box.ItemsSource = categories;
            box.Text = money.Categories.FindCategoryById(id) is Category c && !c.IsDeleted ? c.GetFullName() : string.Empty;
        }
        this.RentalNameBox.Text = building.Name ?? string.Empty;
        this.RentalAddressBox.Text = building.Address ?? string.Empty;
        this.RentalNoteBox.Text = building.Note ?? string.Empty;
        this.RentalOwner1Box.Text = building.OwnershipName1 ?? string.Empty;
        this.RentalOwner2Box.Text = building.OwnershipName2 ?? string.Empty;
        this.RentalPercentage1Box.Text = building.OwnershipPercentage1.ToString(CultureInfo.CurrentCulture);
        this.RentalPercentage2Box.Text = building.OwnershipPercentage2.ToString(CultureInfo.CurrentCulture);
        this.Opened += (_, _) => this.RentalNameBox.Focus();
    }

    /// <summary>Shows the properties of <paramref name="building"/>; returns true when they were changed (OK).</summary>
    public static async Task<bool> EditAsync(MoneyData money, RentBuilding building)
    {
        RentalDialog dialog = new RentalDialog(money, building);
        await Modal.ShowAsync(dialog);
        return dialog.saved;
    }

    /// <summary>Each category box with the building's category id it shows, in the order of the boxes.</summary>
    private (AutoCompleteBox Box, int Id)[] CategoryBoxes(RentBuilding b) =>
    [
        (this.RentalIncomeBox, b.CategoryForIncome), (this.RentalTaxesBox, b.CategoryForTaxes), (this.RentalInterestBox, b.CategoryForInterest),
        (this.RentalRepairsBox, b.CategoryForRepairs), (this.RentalMaintenanceBox, b.CategoryForMaintenance), (this.RentalManagementBox, b.CategoryForManagement),
    ];

    private void ShowError(string message)
    {
        this.RentalErrorText.Text = message;
        this.RentalErrorText.IsVisible = true;
    }

    /// <summary>The id of the category typed in <paramref name="box"/>: -1 (none, the WPF "--N/A--") when empty, null when unknown.</summary>
    private int? CategoryId(AutoCompleteBox box)
    {
        string name = box.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return -1;
        }
        Category? category = this.money!.Categories.FindCategory(name);
        if (category == null || category.IsDeleted)
        {
            this.ShowError($"There is no category named \"{name}\": pick one from the list, or leave it empty.");
            return null;
        }
        return category.Id;
    }

    private bool TryGetPercentage(TextBox box, out decimal value)
    {
        string text = box.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            value = 0;
            return true;
        }
        if (!decimal.TryParse(text.TrimEnd('%'), NumberStyles.Number, CultureInfo.CurrentCulture, out value))
        {
            this.ShowError($"'{text}' is not a percentage.");
            return false;
        }
        return true;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.building == null)
        {
            return;
        }
        string name = this.RentalNameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            this.ShowError("Type a name for the rental property.");
            return;
        }
        int?[] ids = this.CategoryBoxes(this.building).Select(b => this.CategoryId(b.Box)).ToArray();
        if (ids.Any(id => id == null)
            || !this.TryGetPercentage(this.RentalPercentage1Box, out decimal percentage1)
            || !this.TryGetPercentage(this.RentalPercentage2Box, out decimal percentage2))
        {
            return;
        }
        RentBuilding b = this.building;
        b.Name = name;
        b.Address = this.RentalAddressBox.Text?.Trim() ?? string.Empty;
        b.Note = this.RentalNoteBox.Text ?? string.Empty;
        b.CategoryForIncome = ids[0]!.Value;
        b.CategoryForTaxes = ids[1]!.Value;
        b.CategoryForInterest = ids[2]!.Value;
        b.CategoryForRepairs = ids[3]!.Value;
        b.CategoryForMaintenance = ids[4]!.Value;
        b.CategoryForManagement = ids[5]!.Value;
        b.OwnershipName1 = this.RentalOwner1Box.Text?.Trim() ?? string.Empty;
        b.OwnershipName2 = this.RentalOwner2Box.Text?.Trim() ?? string.Empty;
        b.OwnershipPercentage1 = percentage1;
        b.OwnershipPercentage2 = percentage2;
        this.saved = true;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
