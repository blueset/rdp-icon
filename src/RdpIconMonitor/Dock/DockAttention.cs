using RdpIconMonitor.Windows;

namespace RdpIconMonitor.Dock;

internal sealed class DockAttention
{
    private enum State { Checking, Inactive, Alerting }

    // The shell sends only an HWND. Bind it to a process lifetime on the next snapshot.
    private readonly HashSet<nint> pending = [];
    private readonly Dictionary<WindowIdentity, State> tracked = [];

    public void Notify(nint handle, bool flashing)
    {
        if (flashing) pending.Add(handle);
        else
        {
            pending.Remove(handle);
            foreach (var window in tracked.Keys.Where(window => window.Handle == handle))
                tracked[window] = State.Inactive;
        }
    }

    public List<WindowIdentity> Reconcile(IReadOnlyList<HostWindowSnapshot> hosts)
    {
        var checks = new List<WindowIdentity>();
        var eligible = new HashSet<WindowIdentity>();
        foreach (var host in hosts)
        {
            if (!host.Configuration.Enabled || !host.Configuration.TaskbarAlerts) continue;
            var identity = host.Window.Identity;
            eligible.Add(identity);
            if (host.Window.Foreground) tracked[identity] = State.Inactive;
            else if (pending.Contains(identity.Handle)) tracked[identity] = State.Alerting;
            else if (tracked.TryAdd(identity, State.Checking)) checks.Add(identity);
        }
        foreach (var window in tracked.Keys.Where(window => !eligible.Contains(window)).ToArray())
            tracked.Remove(window);
        pending.Clear();
        return checks;
    }

    public bool IsChecking(WindowIdentity window) =>
        tracked.TryGetValue(window, out var state) && state == State.Checking;

    public bool CompleteCheck(WindowIdentity window, bool alerting)
    {
        // An activation or a live flash during the background read takes precedence.
        if (!IsChecking(window)) return false;
        tracked[window] = alerting ? State.Alerting : State.Inactive;
        return alerting;
    }

    public bool IsAlerting(HostWindowSnapshot host) =>
        tracked.TryGetValue(host.Window.Identity, out var state) && state == State.Alerting;
}
