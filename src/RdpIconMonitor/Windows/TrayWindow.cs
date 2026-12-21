using System.ComponentModel;
using System.Runtime.InteropServices;

namespace RdpIconMonitor.Windows;

internal enum TrayCommand { Open = 1, Reload, Pause, Startup, Diagnostics, Exit }

internal sealed class TrayWindow : IDisposable
{
    private const uint TrayMessage = 0x8001;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetFocus = 3, NimSetVersion = 4;
    private const uint NifMessage = 1, NifIcon = 2, NifTip = 4, NifInfo = 16, NifShowTip = 128;
    private const uint MfGrayed = 1, MfChecked = 8, MfSeparator = 0x800;
    private readonly NativeMethods.SubclassProc callback;
    private readonly Action<string> report;
    private readonly uint taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
    private readonly uint shellMessage = NativeMethods.RegisterWindowMessage("SHELLHOOK");
    private readonly nint handle;
    private readonly nint normal = LoadIconW(0, 32512);
    private readonly nint warning = LoadIconW(0, 32515);
    private bool registered;
    private bool version4;
    private bool watching;
    private string status = "Starting";
    private string? lastError;

    public bool Paused { get; set; }
    public bool Startup { get; set; }
    public bool MenuOpen { get; private set; }
    public event Action<TrayCommand>? Command;
    public event Action? MenuClosed;
    public event Action? Resumed;
    public event Action<nint, bool>? AttentionChanged;

    public TrayWindow(Action<string> report)
    {
        this.report = report;
        // A message-only HWND would miss TaskbarCreated and power broadcasts.
        handle = CreateWindowExW(0x80, "STATIC", null, 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        if (handle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        callback = WindowProc;
        if (!NativeMethods.SetWindowSubclass(handle, callback, 1, 0))
        {
            DestroyWindow(handle);
            throw new InvalidOperationException("Cannot receive tray callbacks.");
        }
        if (taskbarCreated == 0) report("Cannot register for taskbar restarts.");
        UpdateIcon();
    }

    public void WatchAlerts(bool enabled)
    {
        if (enabled == watching) return;
        if (enabled)
        {
            watching = shellMessage != 0 && NativeMethods.RegisterShellHookWindow(handle);
            if (!watching) report("Taskbar flash notifications unavailable; shell hook registration failed.");
        }
        else
        {
            if (!NativeMethods.DeregisterShellHookWindow(handle))
                report($"Cannot remove shell hook: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
            watching = false;
        }
    }

    public void Update(string state, string? error = null)
    {
        if (registered && status == state && error == lastError) return;
        status = state;
        bool notify = error != lastError;
        lastError = error;
        UpdateIcon(notify ? error : null);
    }

    public void DismissMenu()
    {
        if (MenuOpen && !EndMenu())
            report($"Cannot dismiss tray menu: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
    }

    private void UpdateIcon(string? balloon = null)
    {
        var data = new NotifyIconData(handle)
        {
            Flags = NifMessage | NifIcon | NifTip | NifShowTip,
            CallbackMessage = TrayMessage,
            Icon = lastError is null ? normal : warning,
            Tip = $"RDP icons - {status}"
        };
        if (balloon is not null)
        {
            data.Flags |= NifInfo;
            data.InfoTitle = "RDP icon monitor";
            data.Info = balloon[..Math.Min(255, balloon.Length)];
            data.InfoFlags = 2; // NIIF_WARNING
        }
        if (registered && Shell_NotifyIconW(NimModify, ref data)) return;
        registered = Shell_NotifyIconW(NimAdd, ref data);
        if (!registered)
        {
            report("Cannot add the tray icon; retrying on the next monitor pass.");
            return;
        }
        data.Version = 4;
        version4 = Shell_NotifyIconW(NimSetVersion, ref data);
        if (!version4)
            report("Cannot enable version 4 tray notifications.");
    }

    private nint WindowProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == TrayMessage)
        {
            switch ((uint)lParam & 0xffff)
            {
                case 0x0203: // WM_LBUTTONDBLCLK
                case 0x0401: // NIN_KEYSELECT
                    Command?.Invoke(TrayCommand.Open);
                    break;
                case 0x007b when version4: // WM_CONTEXTMENU
                case 0x0205 when !version4: // WM_RBUTTONUP
                    if (!MenuOpen) ShowMenu(wParam);
                    break;
            }
            return 0;
        }
        if (message == 0x001f && MenuOpen) // WM_CANCELMODE
        {
            DismissMenu();
            return 0;
        }
        if (message != 0 && message == taskbarCreated)
        {
            registered = false;
            UpdateIcon();
        }
        else if (message == 0x0218 && wParam == 0x12) // WM_POWERBROADCAST: automatic resume
            Resumed?.Invoke();
        else if (watching && message == shellMessage && lParam != 0)
        {
            if (wParam == 0x8006) AttentionChanged?.Invoke(lParam, true);
            else if (wParam is 4 or 0x8004) AttentionChanged?.Invoke(lParam, false);
        }
        return NativeMethods.DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu(nint coordinates)
    {
        nint menu = CreatePopupMenu();
        MenuOpen = true;
        try
        {
            if (menu == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            void Add(string? text, TrayCommand command = 0, uint flags = 0)
            {
                if (!AppendMenuW(menu, flags, (nuint)command, text))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            Add(status, flags: MfGrayed);
            Add(null, flags: MfSeparator);
            Add("Open configuration", TrayCommand.Open);
            Add("Reload configuration", TrayCommand.Reload);
            Add(Paused ? "Resume" : "Pause", TrayCommand.Pause);
            Add("Start at login", TrayCommand.Startup, Startup ? MfChecked : 0);
            Add("Open diagnostics", TrayCommand.Diagnostics);
            Add(null, flags: MfSeparator);
            Add("Exit and restore icons", TrayCommand.Exit);
            int x = (short)coordinates, y = (short)(coordinates >> 16);
            if (!version4 || (x == -1 && y == -1))
            {
                if (!NativeMethods.GetCursorPos(out var point)) throw new Win32Exception(Marshal.GetLastWin32Error());
                (x, y) = (point.X, point.Y);
            }
            NativeMethods.SetForegroundWindow(handle);
            uint selected = TrackPopupMenu(menu, 0x100 | 0x2, x, y, 0, handle, 0);
            // Let the shell dismiss this menu before opening another one.
            PostMessageW(handle, 0, 0, 0);
            if (selected != 0) Command?.Invoke((TrayCommand)selected);
            else
            {
                var icon = new NotifyIconData(handle);
                Shell_NotifyIconW(NimSetFocus, ref icon);
            }
        }
        catch (Win32Exception error)
        {
            report($"Cannot open tray menu: {error.Message}");
            Update("Error - see diagnostics", error.Message);
        }
        finally
        {
            if (menu != 0) DestroyMenu(menu);
            MenuOpen = false;
            MenuClosed?.Invoke();
        }
    }

    public void Dispose()
    {
        WatchAlerts(false);
        var icon = new NotifyIconData(handle);
        if (registered) Shell_NotifyIconW(NimDelete, ref icon);
        NativeMethods.RemoveWindowSubclass(handle, callback, 1);
        DestroyWindow(handle);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData(nint window)
    {
        public int Size = Marshal.SizeOf<NotifyIconData>();
        public nint Window = window;
        public uint Id = 1, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint module, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern nint LoadIconW(nint instance, nint name);
    [DllImport("shell32.dll")] private static extern bool Shell_NotifyIconW(uint operation, ref NotifyIconData data);
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EndMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
