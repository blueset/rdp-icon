using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RdpIconMonitor.Windows;

namespace RdpIconMonitor.Dock;

public sealed partial class SessionDockWindow : Window
{
    private const int HeaderHeight = 26, RowHeight = 40, MarginSize = 4;
    private const int WindowStyle = -16, DialogFrame = 0x00400000;
    private const int ExStyle = -20, ToolWindow = 0x80, NoActivate = 0x08000000, AppWindowStyle = 0x40000;
    private const uint NoSize = 0x0001, NoMove = 0x0002, NoZOrder = 0x0004, NoActivation = 0x0010, FrameChanged = 0x0020;
    private static readonly NativeMethods.SubclassProc PreventActivation = WindowProc;
    private readonly nint handle;
    private readonly Func<WindowIdentity, bool> activate;
    private readonly Func<WindowIdentity, bool> minimize;
    private readonly Action<string> report;
    private SessionDockScreenState? state;
    private Rectangle? previousArea;
    private Point? dragOffset;
    private bool userPositioned;
    private bool collapsed;
    private double desiredWidth;

    internal SessionDockWindow(Func<WindowIdentity, bool> activate, Func<WindowIdentity, bool> minimize, Action<string> report)
    {
        this.activate = activate;
        this.minimize = minimize;
        this.report = report;
        InitializeComponent();
        handle = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.IsResizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        AppWindow.IsShownInSwitchers = false;
        // WinUI can leave WS_DLGFRAME on a non-resizable window even with the presenter border disabled.
        UpdateStyle(WindowStyle, DialogFrame, 0);
        UpdateStyle(ExStyle, AppWindowStyle, ToolWindow | NoActivate);
        if (!NativeMethods.SetWindowPos(handle, 0, 0, 0, 0, 0, NoSize | NoMove | NoZOrder | NoActivation | FrameChanged))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!NativeMethods.SetWindowSubclass(handle, PreventActivation, 1, 0))
            throw new InvalidOperationException("Cannot prevent session dock activation.");
        Closed += (_, _) => NativeMethods.RemoveWindowSubclass(handle, PreventActivation, 1);
        UpdateToggle();
    }

    private void UpdateStyle(int index, int remove, int add)
    {
        int style = GetWindowLongW(handle, index);
        if (style == 0 && Marshal.GetLastWin32Error() != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (SetWindowLongW(handle, index, (style & ~remove) | add) == 0 && Marshal.GetLastWin32Error() != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    // Show(false) only covers initial display. Decline activation without discarding the click.
    private static nint WindowProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data) =>
        message is 0x0021 or 0x024B ? 3 : NativeMethods.DefSubclassProc(window, message, wParam, lParam);

    internal void Update(SessionDockScreenState next)
    {
        state = next;
        UpdateRows(next.Sessions);
        if (next.Sessions.Count == 0)
        {
            if (AppWindow.IsVisible) AppWindow.Hide();
            return;
        }
        Position(next.WorkingArea);
        if (!AppWindow.IsVisible) AppWindow.Show(false);
    }

    private void UpdateRows(IReadOnlyList<SessionDockItemState> items)
    {
        while (Rows.Children.Count > items.Count)
            Rows.Children.RemoveAt(Rows.Children.Count - 1);
        double rowWidth = 196;
        for (int i = 0; i < items.Count; i++)
        {
            if (i == Rows.Children.Count)
                Rows.Children.Add(new SessionDockRow(i,
                    identity => RunAction(activate, identity, "activate"),
                    identity => RunAction(minimize, identity, "minimize"),
                    report) { Height = RowHeight });
            var row = (SessionDockRow)Rows.Children[i];
            rowWidth = Math.Max(rowWidth, row.Update(items[i]) + 2);
        }
        desiredWidth = rowWidth + MarginSize * 2;
    }

    private void RunAction(Func<WindowIdentity, bool> action, WindowIdentity identity, string operation)
    {
        try
        {
            if (!action(identity)) report($"Cannot {operation} window 0x{identity.Handle:X}.");
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException)
        {
            report($"Cannot {operation} window 0x{identity.Handle:X}: {error.Message}");
        }
    }

    private Rectangle PixelBounds => new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

    private void Position(Rectangle area, bool alignBottom = false)
    {
        // GetDpiForWindow follows the HWND, not the monitor we're about to move to.
        var bounds = PixelBounds;
        if (previousArea is null || !area.IntersectsWith(bounds))
            AppWindow.MoveAndResize(new(area.Left, area.Top, 190, HeaderHeight));
        uint dpi = NativeMethods.GetDpiForWindow(handle);
        if (dpi == 0) throw new InvalidOperationException("Cannot determine session dock DPI.");
        int count = Rows.Children.Count;
        double height = HeaderHeight + (collapsed ? 0 : MarginSize * 2 + count * RowHeight + (count - 1) * Rows.Spacing);
        var size = DockPlacement.PixelSize(desiredWidth, height, dpi, area);
        var frame = AppWindow.Size;
        var client = AppWindow.ClientSize;
        size.Width = Math.Min(area.Width, size.Width + frame.Width - client.Width);
        size.Height = Math.Min(area.Height, size.Height + frame.Height - client.Height);
        Point location;
        if (alignBottom) location = DockPlacement.BottomAlignedLocation(bounds, size, area);
        else if (!userPositioned && dragOffset is null)
            location = DockPlacement.DefaultLocation(area, size, (int)Math.Round(MarginSize * dpi / 96d));
        else
        {
            var old = previousArea ?? area;
            location = DockPlacement.Clamp(new(area.Left + bounds.Left - old.Left, area.Top + bounds.Top - old.Top), area, size);
        }
        previousArea = area;
        if (!NativeMethods.SetWindowPos(handle, -1, location.X, location.Y, size.Width, size.Height, NoActivation))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot position the session dock.");
    }

    private void StartDrag(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(Header).Properties.IsLeftButtonPressed || !TryGetCursor(out var cursor)) return;
        if (Header.CapturePointer(args.Pointer))
            dragOffset = new(cursor.X - PixelBounds.Left, cursor.Y - PixelBounds.Top);
    }

    private bool TryGetCursor(out NativeMethods.Point cursor)
    {
        if (NativeMethods.GetCursorPos(out cursor)) return true;
        report($"Cannot read dock drag position: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        return false;
    }

    private void MoveDrag(object sender, PointerRoutedEventArgs args)
    {
        if (dragOffset is not Point offset || state is null || !TryGetCursor(out var cursor)) return;
        var desired = new Point(cursor.X - offset.X, cursor.Y - offset.Y);
        var bounds = PixelBounds;
        var location = DockPlacement.Clamp(desired, state.WorkingArea, bounds.Size);
        if (location == bounds.Location) return;
        if (NativeMethods.SetWindowPos(handle, 0, location.X, location.Y, 0, 0, NoSize | NoZOrder | NoActivation))
            userPositioned = true;
        else
            report($"Cannot move session dock: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
    }

    private void StopDrag(object sender, PointerRoutedEventArgs args) => Header.ReleasePointerCapture(args.Pointer);
    private void EndDrag(object sender, PointerRoutedEventArgs args) => dragOffset = null;

    private void ToggleCollapsed(object sender, RoutedEventArgs args)
    {
        try
        {
            collapsed = !collapsed;
            UpdateToggle();
            if (state is not null) Position(state.WorkingArea, alignBottom: true);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException or COMException)
        {
            report($"Cannot resize session dock: {error.Message}");
        }
    }

    private void UpdateToggle()
    {
        Viewport.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        ToggleIcon.Glyph = collapsed ? "\uE70E" : "\uE70D";
        string label = collapsed ? "Expand session dock" : "Collapse session dock";
        AutomationProperties.SetName(Toggle, label);
        ToolTipService.SetToolTip(Toggle, label);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongW(nint window, int index, int value);
}
