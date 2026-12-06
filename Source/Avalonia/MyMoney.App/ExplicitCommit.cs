using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.VisualTree;

namespace MyMoney.App;

/// <summary>
/// Grids bind their editable cells with UpdateSourceTrigger=Explicit, because the core acts on every value it is given
/// (a payee name creates a payee...). This writes a cell's value once, when the cell is committed.
/// </summary>
public static class ExplicitCommit
{
    /// <summary>The editor control and the property its binding writes, for a cell's editing element.</summary>
    public static (Control Element, AvaloniaProperty Property)? FindTarget(Control editingElement) => editingElement switch
    {
        AutoCompleteBox box => (box, AutoCompleteBox.TextProperty),
        TextBox box => (box, TextBox.TextProperty),
        ComboBox box => (box, ComboBox.SelectedItemProperty),
        CheckBox box => (box, CheckBox.IsCheckedProperty),
        CalendarDatePicker picker => (picker, CalendarDatePicker.SelectedDateProperty),
        Control other when other.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault() is ComboBox box
            => (box, ComboBox.SelectedItemProperty),
        Control other when other.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault() is CheckBox box
            => (box, CheckBox.IsCheckedProperty),
        Control other when other.GetVisualDescendants().OfType<CalendarDatePicker>().FirstOrDefault() is CalendarDatePicker picker
            => (picker, CalendarDatePicker.SelectedDateProperty),
        _ => null,
    };

    /// <summary>
    /// Writes the cell being committed to its source. Cancels the commit (keeping the cell in edit) when the core throws,
    /// reporting why through <paramref name="message"/>, or when a converter flagged the value as invalid.
    /// <paramref name="before"/> runs first, with the editor (to offer to create something typed, say).
    /// </summary>
    public static void OnCellEditEnding(DataGridCellEditEndingEventArgs e, Action<string>? message, Action<Control>? before = null)
    {
        if (e.EditAction != DataGridEditAction.Commit || FindTarget(e.EditingElement) is not (Control element, AvaloniaProperty property))
        {
            return;
        }
        before?.Invoke(element);
        try
        {
            BindingOperations.GetBindingExpressionBase(element, property)?.UpdateSource();
        }
        catch (Exception ex)
        {
            // the core refused the value
            message?.Invoke(ex.Message);
            e.Cancel = true;
            return;
        }
        if (DataValidationErrors.GetHasErrors(element))
        {
            e.Cancel = true;
        }
    }
}
