using System.Runtime.InteropServices;
using System.Text;

namespace BitBrush.App.Services;

/// <summary>
/// Completes the freedesktop startup-notification handshake on X11.
/// <para>
/// When a desktop shell launches the app it passes a startup ID in <c>DESKTOP_STARTUP_ID</c> and shows a busy
/// cursor (GNOME also keeps the dock icon back) until the app reports that it has started. GNOME on Wayland
/// does this even when the desktop entry says <c>StartupNotify=false</c>. Avalonia never reports it, so without
/// this class the shell waits for its 15-second timeout. The app's window runs under X11/XWayland, so the
/// handshake is the X11 one: tag the window with <c>_NET_STARTUP_ID</c> and broadcast a
/// <c>remove: ID="…"</c> message on the root window.
/// </para>
/// </summary>
public static class StartupNotification
{
    private const string EnvVar = "DESKTOP_STARTUP_ID";
    private static string? _startupId;
    private static bool _completed;

    /// <summary>
    /// Reads the startup ID and removes it from the environment so that child processes (and any second
    /// launch that forwards to this instance) do not reuse it. Call once, first thing in <c>Main</c>.
    /// </summary>
    public static void Capture()
    {
        var id = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrWhiteSpace(id)) return;
        _startupId = id;
        Environment.SetEnvironmentVariable(EnvVar, null);
    }

    /// <summary>Tags <paramref name="xWindow"/> with the startup ID, then reports startup as complete.</summary>
    public static void Complete(IntPtr xWindow) => Send(xWindow);

    /// <summary>Reports startup as complete without a window (the launch was forwarded to a running instance).</summary>
    public static void Complete() => Send(IntPtr.Zero);

    private static void Send(IntPtr appWindow)
    {
        if (_completed || _startupId is null || !OperatingSystem.IsLinux()) return;
        _completed = true;
        try
        {
            IntPtr display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero) return;
            try
            {
                IntPtr root = XDefaultRootWindow(display);
                if (appWindow != IntPtr.Zero)
                {
                    IntPtr netStartupId = XInternAtom(display, "_NET_STARTUP_ID", false);
                    IntPtr utf8 = XInternAtom(display, "UTF8_STRING", false);
                    byte[] value = Encoding.UTF8.GetBytes(_startupId);
                    XChangeProperty(display, appWindow, netStartupId, utf8, 8, PropModeReplace, value, value.Length);
                }

                // The message travels as 20-byte chunks: the first under _NET_STARTUP_INFO_BEGIN, the rest under
                // _NET_STARTUP_INFO, terminated by a NUL byte. The event window is a throwaway window of ours.
                IntPtr begin = XInternAtom(display, "_NET_STARTUP_INFO_BEGIN", false);
                IntPtr more = XInternAtom(display, "_NET_STARTUP_INFO", false);
                IntPtr sender = XCreateSimpleWindow(display, root, -100, -100, 1, 1, 0, IntPtr.Zero, IntPtr.Zero);
                byte[] message = Encoding.UTF8.GetBytes($"remove: ID=\"{Escape(_startupId)}\"\0");
                IntPtr ev = Marshal.AllocHGlobal(XEventSize);
                var zeros = new byte[XEventSize];
                try
                {
                    for (int offset = 0; offset < message.Length; offset += 20)
                    {
                        Marshal.Copy(zeros, 0, ev, XEventSize);
                        Marshal.WriteInt32(ev, 0, ClientMessage);
                        Marshal.WriteInt32(ev, 16, 1);                    // send_event
                        Marshal.WriteIntPtr(ev, 24, display);
                        Marshal.WriteIntPtr(ev, 32, sender);
                        Marshal.WriteIntPtr(ev, 40, offset == 0 ? begin : more);
                        Marshal.WriteInt32(ev, 48, 8);                    // format: 8-bit data
                        int count = Math.Min(20, message.Length - offset);
                        Marshal.Copy(message, offset, ev + 56, count);
                        XSendEvent(display, root, false, PropertyChangeMask, ev);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ev);
                }
                XDestroyWindow(display, sender);
                XFlush(display);
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
        catch (Exception)
        {
            // No X11 (or no libX11): there is nothing to notify, and startup must never fail because of this.
        }
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    // Xlib, 64-bit layout of XClientMessageEvent inside the 192-byte XEvent union:
    // type@0, serial@8, send_event@16, display@24, window@32, message_type@40, format@48, data@56.
    private const int XEventSize = 192;
    private const int ClientMessage = 33;
    private const int PropModeReplace = 0;
    private static readonly IntPtr PropertyChangeMask = new(1L << 22);
    private const string LibX11 = "libX11.so.6";

    [DllImport(LibX11)] private static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(LibX11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(LibX11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
    [DllImport(LibX11)] private static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);
    [DllImport(LibX11)] private static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode, byte[] data, int nelements);
    [DllImport(LibX11)] private static extern IntPtr XCreateSimpleWindow(IntPtr display, IntPtr parent, int x, int y, uint width, uint height, uint borderWidth, IntPtr border, IntPtr background);
    [DllImport(LibX11)] private static extern int XDestroyWindow(IntPtr display, IntPtr window);
    [DllImport(LibX11)] private static extern int XSendEvent(IntPtr display, IntPtr window, bool propagate, IntPtr eventMask, IntPtr ev);
    [DllImport(LibX11)] private static extern int XFlush(IntPtr display);
}
