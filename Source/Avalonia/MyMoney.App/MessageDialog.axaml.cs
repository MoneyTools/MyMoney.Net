using System;
using System.Linq;
using System.Threading.Tasks;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MyMoney.App.Dialogs;
using Walkabout.Utilities;

namespace MyMoney.App;

/// <summary>
/// Shows the core's messages and questions (<see cref="MessageBoxEx"/>): text, optional details, an icon and
/// OK / OK-Cancel / Yes-No / Yes-No-Cancel buttons.
/// </summary>
public partial class MessageDialog : Window
{
    private readonly MessageBoxResult dismissResult;
    private MessageBoxResult result;

    /// <summary>Required by the XAML loader and previewer.</summary>
    public MessageDialog() : this(new MessageRequest("", "MyMoney", null, MessageBoxButton.OK, MessageBoxImage.None)) { }

    /// <summary>Creates a dialog for <paramref name="request"/>.</summary>
    public MessageDialog(MessageRequest request)
    {
        this.InitializeComponent();
        this.Title = string.IsNullOrEmpty(request.Title) ? "MyMoney" : request.Title;
        this.MessageText.Text = request.Message;
        this.IconText.Text = request.Image switch
        {
            MessageBoxImage.Error => "⛔",
            MessageBoxImage.Warning => "⚠️",
            MessageBoxImage.Question => "❓",
            MessageBoxImage.Information => "ℹ️",
            _ => "",
        };
        this.IconText.IsVisible = this.IconText.Text != "";
        if (!string.IsNullOrEmpty(request.Details))
        {
            this.DetailsText.Text = request.Details;
            this.DetailsExpander.IsVisible = true;
        }

        (string Label, MessageBoxResult Result)[] buttons = request.Buttons switch
        {
            MessageBoxButton.OKCancel => [("OK", MessageBoxResult.OK), ("Cancel", MessageBoxResult.Cancel)],
            MessageBoxButton.YesNo => [("Yes", MessageBoxResult.Yes), ("No", MessageBoxResult.No)],
            MessageBoxButton.YesNoCancel => [("Yes", MessageBoxResult.Yes), ("No", MessageBoxResult.No), ("Cancel", MessageBoxResult.Cancel)],
            _ => [("OK", MessageBoxResult.OK)],
        };

        // Escape or closing the window gives the safe answer: Cancel, else No, else OK.
        this.dismissResult = buttons.Any(b => b.Result == MessageBoxResult.Cancel) ? MessageBoxResult.Cancel
            : buttons.Any(b => b.Result == MessageBoxResult.No) ? MessageBoxResult.No
            : MessageBoxResult.OK;
        this.result = this.dismissResult;

        foreach ((string label, MessageBoxResult value) in buttons)
        {
            Button button = new Button
            {
                Content = label,
                MinWidth = 80,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsDefault = value == buttons[0].Result,
                IsCancel = value == this.dismissResult,
            };
            button.Click += (_, _) =>
            {
                this.result = value;
                this.Close();
            };
            this.ButtonPanel.Children.Add(button);
        }
    }

    /// <summary>Shows <paramref name="request"/> over the active window and returns the answer when it closes.</summary>
    public static async Task<MessageBoxResult> ShowAsync(MessageRequest request)
    {
        MessageDialog dialog = new MessageDialog(request);
        await Modal.ShowAsync(dialog);
        return dialog.result;
    }

    /// <summary>
    /// <see cref="MessageBoxEx.Handler"/> for the core, which expects an answer right away (see <see cref="Modal.Wait"/>).
    /// </summary>
    public static MessageBoxResult Show(MessageRequest request) => Modal.Wait(() => ShowAsync(request));
}
