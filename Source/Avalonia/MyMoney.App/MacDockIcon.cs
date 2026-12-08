using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace MyMoney.App;

/// <summary>
/// Shows the app icon in the macOS Dock. Avalonia ignores <c>Window.Icon</c> on macOS, where the Dock shows the icon of
/// the app bundle, so an app run from <c>dotnet run</c> (no bundle) would get the generic executable icon: this sets
/// <c>NSApplication.applicationIconImage</c> from the same icon the windows use on Windows and Linux.
/// </summary>
internal static class MacDockIcon
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    /// <summary>Sets the Dock icon from <c>avares://MyMoney/Assets/App.ico</c>; does nothing off macOS or on failure.</summary>
    public static void Apply()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        try
        {
            byte[] bytes;
            using (Stream stream = AssetLoader.Open(new Uri("avares://MyMoney/Assets/App.ico")))
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                bytes = memory.ToArray();
            }

            // NSData *data = [NSData dataWithBytes:bytes length:n]; (ImageIO reads .ico, picking the best size for the Dock)
            IntPtr data;
            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                data = SendPtrLong(objc_getClass("NSData"), sel_registerName("dataWithBytes:length:"), pin.AddrOfPinnedObject(), bytes.Length);
            }
            finally
            {
                pin.Free();
            }
            // NSImage *image = [[NSImage alloc] initWithData:data];
            IntPtr image = Send(objc_getClass("NSImage"), sel_registerName("alloc"));
            image = SendPtr(image, sel_registerName("initWithData:"), data);
            if (image == IntPtr.Zero)
            {
                return;
            }
            // [NSApp setApplicationIconImage:image];
            IntPtr app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            SendPtr(app, sel_registerName("setApplicationIconImage:"), image);
        }
        catch (Exception)
        {
            // a missing icon is cosmetic: never stop the app for it
        }
    }

    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendPtrLong(IntPtr receiver, IntPtr selector, IntPtr arg1, long arg2);
}
