using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RdpIconMonitor.Configuration;
using RdpIconMonitor.Dock;
using RdpIconMonitor.Windows;

namespace RdpIconMonitor;

public sealed partial class App : Application
{
    private readonly string configPath;
    private readonly Diagnostics diagnostics;
    private readonly TrayWindow tray;
    private readonly MonitorEngine engine;
    private readonly ConfigurationWatcher watcher;
    private readonly WindowEvents events;
    private readonly EventWaitHandle stop;
    private readonly DispatcherQueueTimer timer;
    private long reloadAt;
    private long lastPass;
    private int workRequested = 1;
    private int reloadRequested = 1;
    private bool working;
    private bool disposed;
    private SessionDockManager? dock;

    internal App(string configPath, string userDirectory, EventWaitHandle stop)
    {
        InitializeComponent();
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        this.configPath = configPath;
        this.stop = stop;
        diagnostics = new(userDirectory);
        engine = new(configPath, diagnostics.Report);
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        watcher = new(configPath, () =>
        {
            Interlocked.Exchange(ref reloadAt, Stopwatch.GetTimestamp());
            RequestReload();
        }, message =>
        {
            diagnostics.Report(message);
            dispatcher.TryEnqueue(() =>
            {
                if (!disposed) ShowError(message);
            });
        });
        events = new(RequestWork);
        tray = new(diagnostics.Report) { Startup = StartupRegistration.Enabled };
        tray.Command += Execute;
        tray.MenuClosed += RequestWork;
        tray.Resumed += RequestReload;
        timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.Tick += Tick;
        timer.Start();
        diagnostics.Report($"Started with configuration {configPath}. Login startup is {(tray.Startup ? "enabled" : "disabled")}.");
    }

    private void RequestWork() => Interlocked.Exchange(ref workRequested, 1);

    private void RequestReload()
    {
        Interlocked.Exchange(ref reloadRequested, 1);
        RequestWork();
    }

    private void Execute(TrayCommand command)
    {
        try
        {
            switch (command)
            {
                case TrayCommand.Open: Open(configPath); break;
                case TrayCommand.Reload: RequestReload(); break;
                case TrayCommand.Pause:
                    tray.Paused = !tray.Paused;
                    RequestWork();
                    break;
                case TrayCommand.Startup:
                    StartupRegistration.Set(!tray.Startup, configPath);
                    tray.Startup = StartupRegistration.Enabled;
                    break;
                case TrayCommand.Diagnostics: Open(diagnostics.DirectoryPath); break;
                case TrayCommand.Exit: stop.Set(); break;
            }
        }
        catch (Exception error) when (IsMonitorError(error))
        {
            diagnostics.Report(error.ToString());
            ShowError(error.Message);
        }
    }

    private async void Tick(DispatcherQueueTimer sender, object args)
    {
        if (working || disposed) return;
        bool restoreOnly = stop.WaitOne(0);
        if (!restoreOnly)
        {
            long changed = Interlocked.Read(ref reloadAt);
            if (changed != 0 && Stopwatch.GetElapsedTime(changed) < TimeSpan.FromMilliseconds(350)) return;
            if (Volatile.Read(ref workRequested) == 0 && Stopwatch.GetElapsedTime(lastPass) < TimeSpan.FromSeconds(2))
                return;
        }
        working = true;
        Interlocked.Exchange(ref workRequested, 0);
        bool force = Interlocked.Exchange(ref reloadRequested, 0) != 0;
        bool paused = tray.Paused;
        try
        {
            bool restored = await Task.Run(() => engine.Run(paused, restoreOnly, force));
            if (restoreOnly && restored)
            {
                // TrackPopupMenu runs a nested message loop. Keep its owner alive until it returns.
                if (tray.MenuOpen) tray.DismissMenu();
                else Shutdown();
                return;
            }
            string state = stop.WaitOne(0) ? "Restoration pending - retrying" :
                engine.Error is not null ? "Error - see diagnostics" :
                !engine.Loaded ? "Inactive - invalid configuration" :
                tray.Paused ? "Paused - original icons restored" : $"Active - {engine.ManagedCount} managed";
            tray.Update(state, engine.Error);
            if (!tray.MenuOpen && !restoreOnly) UpdateDock();
        }
        catch (Exception error) when (IsMonitorError(error))
        {
            diagnostics.Report(error.ToString());
            ShowError(error.Message);
        }
        finally
        {
            working = false;
            lastPass = Stopwatch.GetTimestamp();
        }
    }

    private void UpdateDock()
    {
        if (engine.CurrentConfiguration.Dock?.Enabled != true)
        {
            dock?.Dispose();
            dock = null;
            return;
        }
        try
        {
            dock ??= new(engine.TryActivate, engine.TryMinimize, diagnostics.Report, RequestWork, tray);
            dock.Update(engine.CurrentConfiguration, engine.Snapshots, engine.HostWindows);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or ArgumentException or COMException)
        {
            diagnostics.Report($"Session dock unavailable; icon monitoring continues: {error.Message}");
            dock?.Dispose();
            dock = null;
        }
    }

    private void Shutdown()
    {
        diagnostics.Report("All managed icon assignments restored; exiting.");
        events.Dispose();
        timer.Stop();
        timer.Tick -= Tick;
        disposed = true;
        watcher.Dispose();
        dock?.Dispose();
        engine.Dispose();
        tray.Dispose();
        Exit();
    }

    private static bool IsMonitorError(Exception error) =>
        error is Win32Exception or IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or COMException;

    private void ShowError(string message) => tray.Update("Error - see diagnostics", message);

    private static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}
