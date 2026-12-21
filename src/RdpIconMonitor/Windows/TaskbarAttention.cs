using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Interop.UIAutomationClient;
using Microsoft.Win32.SafeHandles;

namespace RdpIconMonitor.Windows;

internal static class TaskbarAttention
{
    // The shell hook has no replay. Read only the taskbar's accessibility properties
    // on an MTA worker, never from the WinUI thread or the icon reconciliation pass.
    public static HashSet<WindowIdentity> Read(IReadOnlyList<WindowIdentity> windows, Action<string> report)
    {
        var matches = new HashSet<WindowIdentity>();
        try
        {
            var taskbar = FindWindowW("Shell_TrayWnd", null);
            if (taskbar == 0)
            {
                report("Taskbar unavailable for initial attention check; live flash handling continues.");
                return matches;
            }
            IUIAutomation2 automation = new CUIAutomation8();
            automation.ConnectionTimeout = 1000;
            automation.TransactionTimeout = 1000;
            var root = automation.ElementFromHandle(taskbar);
            var buttons = automation.CreatePropertyCondition(
                UIA_PropertyIds.UIA_ClassNamePropertyId, "Taskbar.TaskListButtonAutomationPeer");
            foreach (var window in windows)
            {
                try
                {
                    string? appId = GetAppId(window);
                    if (appId is null) continue;
                    var id = automation.CreatePropertyConditionEx(UIA_PropertyIds.UIA_AutomationIdPropertyId,
                        "Appid: " + appId, PropertyConditionFlags.PropertyConditionFlags_IgnoreCase);
                    var found = root.FindAll(TreeScope.TreeScope_Descendants, automation.CreateAndCondition(buttons, id));
                    if (found.Length != 1) continue;
                    var button = found.GetElement(0);
                    if (RequestsAttention(button.CurrentHelpText) || RequestsAttention(button.CurrentItemStatus))
                        matches.Add(window);
                }
                catch (Exception error) when (error is ExternalException or ArgumentException or InvalidOperationException
                    or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    report($"Cannot check initial taskbar attention for HWND 0x{window.Handle:X}: {error.Message}");
                }
            }
        }
        catch (Exception error) when (error is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            report($"Taskbar attention lookup unavailable; live flash handling continues: {error.Message}");
        }
        return matches;
    }

    internal static bool RequestsAttention(string? text) =>
        text?.Split([',', ';', '\r', '\n'], StringSplitOptions.TrimEntries)
            .Any(part => part.Equals("Attention requested", StringComparison.OrdinalIgnoreCase) ||
                         part.Equals("Requesting attention", StringComparison.OrdinalIgnoreCase)) == true;

    private static string? GetAppId(WindowIdentity window)
    {
        NativeMethods.GetWindowThreadProcessId(window.Handle, out uint pid);
        if (pid != window.ProcessId) return null;
        using var process = Process.GetProcessById(window.ProcessId);
        if (process.StartTime.ToUniversalTime().Ticks != window.ProcessStartTicks) return null;
        var id = new StringBuilder(256);
        uint length = (uint)id.Capacity;
        int result = GetApplicationUserModelId(process.SafeHandle, ref length, id);
        return result switch
        {
            0 => id.ToString(),
            15700 or 15703 => process.MainModule?.FileName, // Unpackaged desktop app
            _ => throw new Win32Exception(result)
        };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowW(string className, string? windowName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder appId);
}
