using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.VisualTree;
using System.Linq;

namespace MyMoney.App;

/// <summary>
/// A text column whose editor suggests values as you type (payees, categories, securities).
/// Like <see cref="DataGridTextColumn"/>, the typed text only reaches the bound property when the row is committed,
/// which matters because the core acts on every value it is given (a new payee name creates a payee).
/// </summary>
public class DataGridAutoCompleteColumn : DataGridTextColumn
{
    /// <summary>Creates the column; its binding targets the editor's text.</summary>
    public DataGridAutoCompleteColumn()
    {
        this.BindingTarget = AutoCompleteBox.TextProperty;
    }

    /// <summary>Supplies the suggestions, read each time a cell starts editing so new payees and categories appear.</summary>
    public Func<IEnumerable<string>>? Suggestions { get; set; }

    /// <summary>How typed text is matched against suggestions. Default: suggestions that start with it.</summary>
    public AutoCompleteFilterMode FilterMode { get; set; } = AutoCompleteFilterMode.StartsWith;

    /// <summary>
    /// Whether the first matching suggestion is filled in ahead of the caret as you type (only sensible with
    /// <see cref="AutoCompleteFilterMode.StartsWith"/>).
    /// </summary>
    public bool CompleteText { get; set; } = true;

    /// <inheritdoc />
    protected override Control GenerateEditingElementDirect(DataGridCell cell, object dataItem)
    {
        return new AutoCompleteBox
        {
            ItemsSource = this.Suggestions?.Invoke() ?? [],
            FilterMode = this.FilterMode,
            IsTextCompletionEnabled = this.CompleteText && this.FilterMode is AutoCompleteFilterMode.StartsWith or AutoCompleteFilterMode.StartsWithCaseSensitive,
            MinimumPrefixLength = 1,
            MaxDropDownHeight = 280,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            BorderThickness = new Thickness(0),
        };
    }

    /// <inheritdoc />
    protected override object PrepareCellForEdit(Control editingElement, RoutedEventArgs editingEventArgs)
    {
        if (editingElement is not AutoCompleteBox box)
        {
            return string.Empty;
        }
        string unedited = box.Text ?? string.Empty;
        box.Focus();
        if (editingEventArgs is TextInputEventArgs typed && !string.IsNullOrEmpty(typed.Text))
        {
            // editing started by typing: replace the value with what was typed
            box.Text = typed.Text;
            box.CaretIndex = typed.Text.Length;
        }
        else
        {
            SelectAllText(box);
        }
        return unedited;
    }

    /// <summary>Selects the editor's text, once its inner text box exists.</summary>
    private static void SelectAllText(AutoCompleteBox box)
    {
        TextBox? inner = box.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
        if (inner != null)
        {
            inner.SelectAll();
            return;
        }
        void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
        {
            box.TemplateApplied -= OnTemplateApplied;
            e.NameScope.Find<TextBox>("PART_TextBox")?.SelectAll();
        }
        box.TemplateApplied += OnTemplateApplied;
    }

    /// <inheritdoc />
    protected override void CancelCellEdit(Control editingElement, object uneditedValue)
    {
        if (editingElement is AutoCompleteBox box)
        {
            box.Text = uneditedValue as string ?? string.Empty;
        }
    }
}
