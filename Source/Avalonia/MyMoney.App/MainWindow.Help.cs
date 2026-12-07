using System;
using System.Reflection;
using Avalonia.Interactivity;
using MyMoney.App.Dialogs;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace MyMoney.App;

/// <summary>The Help menu, ported from WPF (View Changes is left out: it shows the ClickOnce change list WPF downloads).</summary>
public partial class MainWindow
{
    /// <summary>The documentation WPF's View Help opens.</summary>
    public const string HelpUrl = "https://moneytools.github.io/MyMoney.Net/";

    private async void OnHelpAboutClick(object? sender, RoutedEventArgs e)
    {
        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
        await MessageDialog.ShowAsync(new MessageRequest(
            $"MyMoney, Version {version}\n\nData provided by TwelveData, Yahoo, fastforex.io and MarketStack",
            "About", null, MessageBoxButton.OK, MessageBoxImage.Information));
    }

    private void OnViewHelpClick(object? sender, RoutedEventArgs e) => InternetExplorer.OpenUrl(IntPtr.Zero, HelpUrl);

    /// <summary>Opens the folder of the core's log.</summary>
    private void OnViewLogsClick(object? sender, RoutedEventArgs e)
    {
        if (Log.Instance?.LogPath is string path)
        {
            InternetExplorer.OpenUrl(IntPtr.Zero, path);
        }
    }
}
