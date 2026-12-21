using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace RdpIconMonitor;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 3 && args[0] == "--render-only")
            {
                var configuration = Configuration.IconConfiguration.Parse(File.ReadAllText(args[1]));
                Rendering.IconExport.Write(configuration, args[2]);
                return 0;
            }
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            string identity = $"Local\\RdpIconMonitor.{process.SessionId}";
            if (args.SequenceEqual(new[] { "--stop" }))
            {
                if (!EventWaitHandle.TryOpenExisting(identity + ".Stop", out var running))
                    throw new InvalidOperationException("RDP icon monitor is not running in this desktop session.");
                using (running) running.Set();
                return 0;
            }
            if (args.SequenceEqual(new[] { "--help" }))
            {
                Console.WriteLine("RdpIconMonitor [--config <file>]\nRdpIconMonitor --render-only <file> <output-folder>\nRdpIconMonitor --stop");
                return 0;
            }
            if (args.Length != 0 && !(args.Length == 2 && args[0] == "--config"))
                throw new ArgumentException("Use --config <file>, --render-only <file> <output-folder>, --stop, or --help.");
            string userDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RdpIconMonitor");
            Directory.CreateDirectory(userDirectory);
            string config = Path.GetFullPath(args.Length == 2 ? args[1] : Path.Combine(userDirectory, "instances.json"));
            if (args.Length == 0 && !File.Exists(config))
                File.WriteAllText(config, "{\n  \"instances\": []\n}\n");
            using var mutex = new Mutex(true, identity, out bool first);
            if (!first) throw new InvalidOperationException("RDP icon monitor is already running in this desktop session.");
            using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, identity + ".Stop");
            stop.Reset();
            WinRT.ComWrappersSupport.InitializeComWrappers();
            int result = 0;
            Application.Start(_ =>
            {
                var queue = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
                try
                {
                    new App(config, userDirectory, stop);
                }
                catch (Exception error) when (IsStartupError(error))
                {
                    result = 1;
                    ReportError(error, true);
                    queue.EnqueueEventLoopExit();
                }
            });
            return result;
        }
        catch (Exception error) when (IsStartupError(error))
        {
            ReportError(error, args.Length == 0 || args[0] == "--config");
            return 1;
        }
    }

    private static bool IsStartupError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or COMException;

    private static void ReportError(Exception error, bool interactive)
    {
        Console.Error.WriteLine(error.Message);
        if (interactive) MessageBoxW(0, error.Message, "RDP icon monitor", 0x10);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string message, string caption, uint type);
}