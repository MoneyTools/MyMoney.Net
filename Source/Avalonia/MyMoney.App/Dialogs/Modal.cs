using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace MyMoney.App.Dialogs;

/// <summary>Shows dialogs over the app's active window, waiting for them either asynchronously or in place.</summary>
public static class Modal
{
    private static readonly List<Window> open = [];

    /// <summary>The dialogs showing now, oldest first.</summary>
    public static IReadOnlyList<Window> OpenDialogs => open;

    /// <summary>Shows <paramref name="dialog"/> over the active window and completes when it closes.</summary>
    public static async Task ShowAsync(Window dialog)
    {
        open.Add(dialog);
        dialog.Closed += (_, _) => open.Remove(dialog);
        Window? owner = GetOwner();
        if (owner != null)
        {
            await dialog.ShowDialog(owner);
        }
        else
        {
            TaskCompletionSource closed = new TaskCompletionSource();
            dialog.Closed += (_, _) => closed.TrySetResult();
            dialog.Show();
            await closed.Task;
        }
    }

    /// <summary>
    /// Runs <paramref name="show"/> and waits for its result where an answer is needed right away (the core's message
    /// boxes, a grid cell being committed): on the UI thread a nested message loop runs until it completes; from another
    /// thread the call waits for the UI thread.
    /// </summary>
    public static T Wait<T>(Func<Task<T>> show)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            return Dispatcher.UIThread.Invoke(() => Wait(show));
        }
        Task<T> task = show();
        if (!task.IsCompleted)
        {
            DispatcherFrame frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.UIThread.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }

    /// <summary>The app's active window, else its main window, if one is showing.</summary>
    internal static Window? GetOwner()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.Windows.FirstOrDefault(w => w.IsActive && w.IsVisible)
                ?? (desktop.MainWindow is { IsVisible: true } main ? main : null);
        }
        return null;
    }
}
