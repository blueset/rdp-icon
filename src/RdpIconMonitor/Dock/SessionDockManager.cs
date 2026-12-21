using System.ComponentModel;
using System.Runtime.InteropServices;
using RdpIconMonitor.Configuration;
using RdpIconMonitor.Windows;

namespace RdpIconMonitor.Dock;

internal sealed class SessionDockManager : IDisposable
{
    private readonly Dictionary<string, SessionDockWindow> windows = new(StringComparer.OrdinalIgnoreCase);
    private readonly DockAttention attention = new();
    private readonly Func<WindowIdentity, bool> activate;
    private readonly Func<WindowIdentity, bool> minimize;
    private readonly Action<string> report;
    private readonly TrayWindow tray;
    private readonly Action requestWork;
    private bool disposed;

    public SessionDockManager(
        Func<WindowIdentity, bool> activate,
        Func<WindowIdentity, bool> minimize,
        Action<string> report,
        Action requestWork,
        TrayWindow tray)
    {
        this.activate = activate;
        this.minimize = minimize;
        this.report = report;
        this.requestWork = requestWork;
        this.tray = tray;
        tray.AttentionChanged += OnAttentionChanged;
        tray.WatchAlerts(true);
    }

    private void OnAttentionChanged(nint window, bool flashing)
    {
        attention.Notify(window, flashing);
        requestWork();
    }

    public void Update(
        IconConfiguration config,
        IReadOnlyList<WindowSnapshot> snapshots,
        IReadOnlyList<HostWindowSnapshot>? hostSnapshots = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var hostWindows = hostSnapshots ?? [];
        var checks = attention.Reconcile(hostWindows);
        if (checks.Count > 0) CheckExistingAttention(checks);
        if (config.Instances.Length == 0 && !(config.HostApps ?? []).Any(app => app.Enabled))
        {
            foreach (var window in windows.Values) window.Close();
            windows.Clear();
            return;
        }
        var screens = MonitorDisplay.Enumerate()
            .Where(screen => config.Dock?.ShowOnAllMonitors == true || screen.Primary)
            .ToArray();
        var wanted = screens.Select(screen => screen.DeviceName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in windows.Where(pair => !wanted.Contains(pair.Key)).ToArray())
        {
            pair.Value.Close();
            windows.Remove(pair.Key);
        }
        foreach (var screen in screens)
        {
            var state = SessionDockState.Create(
                screen.DeviceName, screen.Bounds, screen.WorkingArea, config, snapshots, hostWindows, attention.IsAlerting);
            if (!windows.TryGetValue(screen.DeviceName, out var window))
            {
                if (state.Sessions.Count == 0) continue;
                window = new SessionDockWindow(activate, minimize, report);
                windows.Add(screen.DeviceName, window);
            }
            window.Update(state);
        }
    }

    private async void CheckExistingAttention(List<WindowIdentity> checks)
    {
        // Explorer may not expose the attention text until the initial flashing finishes.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(6));
            if (disposed) return;
            checks.RemoveAll(window => !attention.IsChecking(window));
            if (checks.Count == 0) return;
            var alerts = await Task.Run(() => TaskbarAttention.Read(checks, report));
            if (disposed) return;
            foreach (var window in checks)
            {
                bool alerting = alerts.Contains(window);
                if ((alerting || attempt > 0) && attention.CompleteCheck(window, alerting))
                    requestWork();
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        tray.AttentionChanged -= OnAttentionChanged;
        tray.WatchAlerts(false);
        foreach (var window in windows.Values)
        {
            try { window.Close(); }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or COMException)
            {
                report($"Cannot close session dock: {error.Message}");
            }
        }
        windows.Clear();
    }
}
