using System;
using System.Threading;
using System.Windows;
using System.Windows.Documents;

namespace Walkabout.Utilities
{
    /// <summary>
    /// Runs delegates on the UI thread. Same API as the WPF version; the host app sets <see cref="Context"/> at startup.
    /// </summary>
    public static class UiDispatcher
    {
        private static SynchronizationContext context;
        private static int uiThreadId;

        /// <summary>The UI thread's synchronization context; setting it records the calling thread as the UI thread.</summary>
        public static SynchronizationContext Context
        {
            get => context;
            set
            {
                uiThreadId = Environment.CurrentManagedThreadId;
                context = value;
            }
        }

        /// <summary>
        /// Same as the WPF property: setting it records the calling thread as the UI thread and runs work through the
        /// dispatcher's synchronization context (none: work runs inline).
        /// </summary>
        public static System.Windows.Threading.Dispatcher CurrentDispatcher
        {
            get => context == null ? null : new System.Windows.Threading.Dispatcher(context);
            set => Context = value?.Context;
        }

        /// <summary>Queues <paramref name="d"/> on the UI thread, or runs it now when already on it.</summary>
        public static object BeginInvoke(Delegate d, params object[] args)
        {
            if (context != null && Environment.CurrentManagedThreadId != uiThreadId)
            {
                context.Post(_ => d.DynamicInvoke(args), null);
                return null;
            }
            return d.DynamicInvoke(args);
        }

        /// <summary>Runs <paramref name="d"/> on the UI thread and waits for its result.</summary>
        public static object Invoke(Delegate d, params object[] args)
        {
            if (context != null && Environment.CurrentManagedThreadId != uiThreadId)
            {
                object result = null;
                context.Send(_ => result = d.DynamicInvoke(args), null);
                return result;
            }
            return d.DynamicInvoke(args);
        }
    }

    /// <summary>A question or notice the core wants to show the user.</summary>
    /// <param name="Message">Main text.</param>
    /// <param name="Title">Window title.</param>
    /// <param name="Details">Optional extra text (for example a stack trace).</param>
    /// <param name="Buttons">Buttons to offer.</param>
    /// <param name="Image">Icon to show.</param>
    public sealed record MessageRequest(string Message, string Title, string Details, MessageBoxButton Buttons, MessageBoxImage Image);

    /// <summary>
    /// Shows messages for the core. Same overloads as the WPF version; the host app supplies <see cref="Handler"/>.
    /// </summary>
    public static class MessageBoxEx
    {
        /// <summary>
        /// Shows a request and returns the user's answer. Without a host handler the message is written to the
        /// console and the default answer is returned: OK, or Cancel/No for questions, so nothing happens silently.
        /// </summary>
        public static Func<MessageRequest, MessageBoxResult> Handler { get; set; } = DefaultHandler;

        /// <summary>Shows a message with details, buttons and an icon.</summary>
        public static MessageBoxResult Show(string message, string title, string details, MessageBoxButton buttonOption, MessageBoxImage image)
            => Handler(new MessageRequest(message, title, details, buttonOption, image));

        /// <summary>Shows a message with details.</summary>
        public static MessageBoxResult Show(string message, string title, string details)
            => Show(message, title, details, MessageBoxButton.OK, MessageBoxImage.None);

        /// <summary>Shows a message with buttons and an icon.</summary>
        public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
            => Show(message, title, null, buttons, image);

        /// <summary>Shows a message with buttons.</summary>
        public static MessageBoxResult Show(string message, string title, MessageBoxButton buttons)
            => Show(message, title, null, buttons, MessageBoxImage.None);

        /// <summary>Shows a message with a title.</summary>
        public static MessageBoxResult Show(string message, string title)
            => Show(message, title, null, MessageBoxButton.OK, MessageBoxImage.None);

        /// <summary>Shows a message.</summary>
        public static MessageBoxResult Show(string message)
            => Show(message, null, null, MessageBoxButton.OK, MessageBoxImage.None);

        private static MessageBoxResult DefaultHandler(MessageRequest request)
        {
            Console.Error.WriteLine($"[{request.Title}] {request.Message} {request.Details}");
            return request.Buttons switch
            {
                MessageBoxButton.OK => MessageBoxResult.OK,
                MessageBoxButton.YesNo => MessageBoxResult.No,
                _ => MessageBoxResult.Cancel,
            };
        }
    }

    /// <summary>The few operating-system calls the core makes, done portably.</summary>
    public static class NativeMethods
    {
        /// <summary>Milliseconds since the system started (wraps around), like Win32 GetTickCount.</summary>
        public static uint TickCount => unchecked((uint)Environment.TickCount);

        /// <summary>
        /// Same result as the WPF method, which builds a cleaned-up name but returns the original: the name unchanged.
        /// Attachment and statement folders are named after accounts with it, so both apps must agree on the name.
        /// </summary>
        internal static string GetValidFileName(string name) => name;

        /// <summary>Plays a sound file. Not supported off Windows yet: does nothing and returns false.</summary>
        public static bool PlaySound(string path, IntPtr module, int flags) => false;
    }

    /// <summary>Opens links in the user's default browser.</summary>
    public static class InternetExplorer
    {
        /// <summary>
        /// Opens a URL or file. Defaults to the operating system's handler; tests replace it so nothing is launched.
        /// </summary>
        public static Action<string> Handler { get; set; } = url =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

        /// <summary>Opens <paramref name="url"/> through <see cref="Handler"/>.</summary>
        public static void OpenUrl(IntPtr owner, string url) => Handler?.Invoke(url);

        /// <summary>WPF opens an exported XML file in its editor; here it opens with the default handler.</summary>
        public static void EditTransform(IntPtr owner, string path) => OpenUrl(owner, path);
    }
}

namespace Walkabout.Controls
{
    /// <summary>
    /// Receives messages from online services (stock quotes, exchange rates). The host app subscribes to
    /// <see cref="ParagraphAppended"/> to show them; this class is also the service-provider key, as in WPF.
    /// </summary>
    public class OutputPane
    {
        /// <summary>Raised for each message appended.</summary>
        public event EventHandler<Paragraph> ParagraphAppended;

        /// <summary>Raised when the core starts a new batch of messages under a heading.</summary>
        public event EventHandler<string> HeadingAppended;

        /// <summary>Raised when the core clears previous messages.</summary>
        public event EventHandler Cleared;

        /// <summary>Raised when the core asks for the pane to be shown.</summary>
        public event EventHandler ShowRequested;

        /// <summary>Appends a message.</summary>
        public void AppendParagraph(Paragraph p) => this.ParagraphAppended?.Invoke(this, p);

        /// <summary>Clears previous messages.</summary>
        public void Clear() => this.Cleared?.Invoke(this, EventArgs.Empty);

        /// <summary>Starts a new batch of messages under <paramref name="heading"/>.</summary>
        public void AppendHeading(string heading) => this.HeadingAppended?.Invoke(this, heading);

        /// <summary>Asks the host to bring the pane into view.</summary>
        public void Show() => this.ShowRequested?.Invoke(this, EventArgs.Empty);
    }
}
