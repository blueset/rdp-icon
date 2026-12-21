using RdpIconMonitor.Configuration;
using RdpIconMonitor.Dock;
using RdpIconMonitor.Windows;

namespace RdpIconMonitor.Tests;

public class SessionDockStateTests
{
    private static IconConfiguration Configuration() => new([
        new("One", 30, Label: "First"),
        new("Two", 150, Label: "Second"),
        new("Missing", 270)
    ]);

    [Fact]
    public void IncludesOnlyConfiguredWindowsMeaningfullyIntersectingTheScreen()
    {
        var second = Snapshot(2, "Two", new(100, 100, 700, 500), foreground: true, zOrder: 4);
        var state = SessionDockState.Create(
            "screen",
            new(0, 0, 1000, 800),
            new(0, 0, 1000, 760),
            Configuration(),
            [
                Snapshot(1, "one", new(20, 20, 700, 700), zOrder: 2),
                second,
                Snapshot(3, "Missing", new(999, 100, 300, 300)),
                Snapshot(4, "Unconfigured", new(0, 0, 900, 900), foreground: true, zOrder: 0)
            ]);

        Assert.Collection(state.Sessions,
            first =>
            {
                Assert.True(first.Available);
                Assert.False(first.Current);
                Assert.Equal("First", first.Label);
                Assert.Equal(new WindowIdentity(1, 1, 1), first.Identity);
            },
            item =>
            {
                Assert.True(item.Available);
                Assert.True(item.Current);
                Assert.Equal("Second", item.Label);
                Assert.Equal(second.Identity, item.Identity);
            });
    }

    [Fact]
    public void IncludesVisibleMinimizedWindowsButExcludesHiddenWindows()
    {
        var minimized = Snapshot(1, "One", new(100, 100, 300, 300), minimized: true);
        var state = SessionDockState.Create(
            "screen",
            new(0, 0, 1000, 800),
            new(0, 0, 1000, 760),
            Configuration(),
            [
                minimized,
                Snapshot(2, "Two", new(100, 100, 300, 300), visible: false),
                Snapshot(3, "Missing", new(1200, 100, 300, 300))
            ]);

        var session = Assert.Single(state.Sessions);
        Assert.Equal(minimized.Identity, session.Identity);
        Assert.False(session.Current);
        Assert.True(session.Minimized);
    }

    [Fact]
    public void RetainsTheHighestPriorityExactWindowIdentityForActions()
    {
        var background = Snapshot(1, "One", new(0, 0, 500, 500), zOrder: 0);
        var foreground = Snapshot(2, "ONE", new(100, 100, 500, 500), foreground: true, zOrder: 5);
        var state = SessionDockState.Create(
            "screen",
            new(0, 0, 1000, 800),
            new(0, 0, 1000, 760),
            Configuration(),
            [background, foreground]);

        var session = Assert.Single(state.Sessions);
        Assert.Equal(foreground.Identity, session.Identity);
        Assert.True(session.Current);
    }

    [Fact]
    public void IncludesHostAppsAndSelectsCurrentAcrossRdpAndHostWindows()
    {
        var config = Configuration() with
        {
            HostApps =
            [
                new("Teams", "ms-teams", "Teams", 200, true),
                new("Outlook", "olk", "Mail", 40)
            ]
        };
        var rdp = Snapshot(1, "One", new(20, 20, 500, 500), zOrder: 5);
        var teams = HostSnapshot("Teams", 2, new(600, 100, 300, 300), foreground: true, zOrder: 1);
        var outlook = HostSnapshot("Outlook", 3, new(100, 100, 300, 300), minimized: true, zOrder: 2);

        var state = SessionDockState.Create(
            "screen",
            new(0, 0, 1000, 800),
            new(0, 0, 1000, 760),
            config,
            [rdp],
            [outlook, teams],
            snapshot => snapshot.Configuration.TaskbarAlerts &&
                snapshot.Configuration.Name == "Teams");

        Assert.Collection(state.Sessions,
            first => Assert.False(first.Current),
            teamsItem =>
            {
                Assert.Equal("Teams", teamsItem.Label);
                Assert.True(teamsItem.Current);
                Assert.False(teamsItem.Alerting);
                Assert.False(teamsItem.Minimized);
                Assert.Equal(teams.Window.Identity, teamsItem.Identity);
            },
            outlookItem =>
            {
                Assert.Equal("Mail", outlookItem.Label);
                Assert.False(outlookItem.Current);
                Assert.False(outlookItem.Alerting);
                Assert.True(outlookItem.Minimized);
            });
    }

    [Fact]
    public void NoFallbackToTopmostWhenAnotherAppIsForeground()
    {
        var area = new Rectangle(0, 0, 1000, 800);
        var config = Configuration() with { HostApps = [new("Teams", "ms-teams", TaskbarAlerts: true)] };
        var state = SessionDockState.Create("screen", area, area, config,
            [Snapshot(1, "One", area, zOrder: 1), Snapshot(2, "Other", area, foreground: true)],
            [HostSnapshot("Teams", 3, area, minimized: true)], _ => true);

        Assert.All(state.Sessions, item => Assert.False(item.Current));
        Assert.True(state.Sessions[1].Alerting);
        Assert.True(state.Sessions[1].Minimized);
    }

    [Fact]
    public void FlashPersistsUntilActivationButDoesNotFollowRecycledHandles()
    {
        var host = HostSnapshot("Teams", 3, new(0, 0, 400, 400));
        var attention = new DockAttention();
        attention.Notify(3, true);
        attention.Reconcile([host]);
        attention.Reconcile([host]);
        Assert.True(attention.IsAlerting(host));
        attention.Notify(3, false);
        Assert.False(attention.IsAlerting(host));

        attention.Notify(3, true);
        attention.Reconcile([host]);
        var replacement = host with { Window = host.Window with { Identity = new(3, 99, 100) } };
        attention.Reconcile([replacement]);
        Assert.False(attention.IsAlerting(replacement));
        Assert.False(attention.IsAlerting(host));
    }

    [Fact]
    public void ForegroundSnapshotOrDisablingAlertsClearsPendingAttention()
    {
        var host = HostSnapshot("Teams", 3, new(0, 0, 400, 400));
        var attention = new DockAttention();
        attention.Notify(3, true);
        attention.Reconcile([host]);
        attention.Reconcile([host with { Window = host.Window with { Foreground = true } }]);
        attention.Reconcile([host]);
        Assert.False(attention.IsAlerting(host));
        attention.Notify(3, true);
        attention.Reconcile([host with { Configuration = host.Configuration with { TaskbarAlerts = false } }]);
        attention.Reconcile([host]);
        Assert.False(attention.IsAlerting(host));
    }

    [Fact]
    public void InitialAttentionIsReadOncePerEligibleWindowAndPersistsUntilActivation()
    {
        var host = HostSnapshot("Teams", 3, new(0, 0, 400, 400), minimized: true);
        var attention = new DockAttention();
        var window = Assert.Single(attention.Reconcile([host]));
        Assert.Equal(host.Window.Identity, window);
        Assert.Empty(attention.Reconcile([host]));
        Assert.True(attention.CompleteCheck(window, true));
        Assert.Empty(attention.Reconcile([host]));
        Assert.True(attention.IsAlerting(host));
        attention.Notify(window.Handle, false);
        Assert.Empty(attention.Reconcile([host]));
        Assert.False(attention.IsAlerting(host));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveActivationOrFlashTakesPrecedenceOverLateInitialResult(bool flash)
    {
        var host = HostSnapshot("Teams", 3, new(0, 0, 400, 400));
        var attention = new DockAttention();
        var window = Assert.Single(attention.Reconcile([host]));
        attention.Notify(window.Handle, flash);
        attention.Reconcile([host]);
        Assert.False(attention.CompleteCheck(window, !flash));
        Assert.Equal(flash, attention.IsAlerting(host));
    }

    [Fact]
    public void InitialLookupSkipsForegroundAndOptedOutAppsAndRejectsRecycledWindows()
    {
        var host = HostSnapshot("Teams", 3, new(0, 0, 400, 400));
        var attention = new DockAttention();
        Assert.Empty(attention.Reconcile([host with { Configuration = host.Configuration with { TaskbarAlerts = false } }]));
        Assert.Empty(attention.Reconcile([host with { Window = host.Window with { Foreground = true } }]));
        Assert.Empty(attention.Reconcile([host]));
        attention.Reconcile([]);
        var old = Assert.Single(attention.Reconcile([host]));
        var replacement = host with { Window = host.Window with { Identity = new(3, 31, 500) } };
        Assert.Equal(replacement.Window.Identity, Assert.Single(attention.Reconcile([replacement])));
        Assert.False(attention.CompleteCheck(old, true));
        Assert.False(attention.IsAlerting(replacement));
    }

    [Theory]
    [InlineData("Attention requested, 1 notification", true)]
    [InlineData("Running, Requesting attention", true)]
    [InlineData("1 notification", false)]
    [InlineData("No attention requested", false)]
    [InlineData(null, false)]
    public void OnlyExplicitTaskbarAttentionCounts(string? text, bool expected) =>
        Assert.Equal(expected, TaskbarAttention.RequestsAttention(text));

    [Fact]
    public void HostAppRowsRequireTheirConfiguredMainWindowSnapshot()
    {
        var config = Configuration() with
        {
            HostApps = [new("Teams", "ms-teams")]
        };
        var state = SessionDockState.Create(
            "screen",
            new(0, 0, 1000, 800),
            new(0, 0, 1000, 760),
            config,
            [],
            [HostSnapshot("Another configuration", 10, new(10, 10, 300, 300))]);

        Assert.Empty(state.Sessions);
    }

    [Fact]
    public void OmitsDisabledHostAppsAndTheirAlerts()
    {
        var disabled = new DockHostApp("Teams", "ms-teams", TaskbarAlerts: true, Enabled: false);
        var config = Configuration() with { HostApps = [disabled] };
        bool checkedAlert = false;

        var state = SessionDockState.Create(
            "screen",
            new(0, 0, 1000, 800),
            new(0, 0, 1000, 760),
            config,
            [],
            [new(disabled, Snapshot(
                10,
                "Teams",
                new(10, 10, 300, 300),
                foreground: true))],
            _ =>
            {
                checkedAlert = true;
                return true;
            });

        Assert.Empty(state.Sessions);
        Assert.False(checkedAlert);
    }

    [Fact]
    public void MinimizedHostWindowOffAllScreensUsesPrimaryMonitorBounds()
    {
        var primary = new Rectangle(0, 0, 1920, 1080);
        var bounds = HostWindowSystem.ResolveScreenBounds(
            new(28, -718, 319, 215),
            minimized: true,
            [primary],
            primary);

        Assert.True(Rectangle.Intersect(primary, bounds).Width >= 32);
        Assert.True(Rectangle.Intersect(primary, bounds).Height >= 32);
    }

    private static WindowSnapshot Snapshot(
        int handle,
        string title,
        Rectangle bounds,
        bool visible = true,
        bool minimized = false,
        bool foreground = false,
        int zOrder = 0) =>
        new(
            new(handle, handle, handle),
            title,
            16,
            32,
            bounds,
            visible,
            minimized,
            foreground,
            zOrder);

    private static HostWindowSnapshot HostSnapshot(
        string name,
        int handle,
        Rectangle bounds,
        bool minimized = false,
        bool foreground = false,
        int zOrder = 0) =>
        new(
            new(name, name, name == "Teams" ? "Teams" : name, 200, true),
            Snapshot(handle, "Actual window title", bounds, minimized: minimized,
                foreground: foreground, zOrder: zOrder));
}
