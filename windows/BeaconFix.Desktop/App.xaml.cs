using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using BeaconFix.Core;
using BeaconFix.Desktop.Controls;

namespace BeaconFix.Desktop;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _ipcCts;

    private static readonly string DesktopTag = SanitizeToken(GetCurrentDesktopName());
    internal static string PipeName => $"BeaconFix.Desktop.IPC.{Environment.UserName}.{DesktopTag}";
    private static string MutexName => $@"Local\FalconTechnix.BeaconFix.Desktop.{DesktopTag}";

    static App()
    {
        try
        {
            // Belt-and-suspenders alongside app.manifest PerMonitorV2 declaration.
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                $"{DateTimeOffset.Now:O} startup local={Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)} temp={Path.GetTempPath()} args={string.Join(' ', e.Args)}{Environment.NewLine}");
        }
        catch { /* diagnostics */ }

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                    $"{DateTimeOffset.Now:O} dispatcher: {args.Exception}{Environment.NewLine}");
            }
            catch { /* diagnostics */ }
            MessageBox.Show(args.Exception.Message, "BeaconFix", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var exportIdx = Array.FindIndex(e.Args, a => a.Equals("--export-icons", StringComparison.OrdinalIgnoreCase));
        if (exportIdx >= 0)
        {
            var outDir = exportIdx + 1 < e.Args.Length
                ? e.Args[exportIdx + 1]
                : Path.Combine(BeaconPaths.LocalAppData, "weather-icons");
            WeatherIconControl.ExportAllPngs(outDir, 128);
            Shutdown(0);
            return;
        }

        var enableOsLoc = e.Args.Any(a => a.Equals("--enable-os-location", StringComparison.OrdinalIgnoreCase));
        var syncOsLoc = e.Args.Any(a => a.Equals("--sync-os-location", StringComparison.OrdinalIgnoreCase));
        if (enableOsLoc || syncOsLoc)
        {
            var code = WindowsOsLocationSync.RunElevatedCliMode(e.Args, installTask: enableOsLoc);
            Shutdown(code);
            return;
        }

        var isScreenshot = e.Args.Any(a => a.Equals("--screenshot", StringComparison.OrdinalIgnoreCase));
        if (!isScreenshot)
        {
            _instanceMutex = new Mutex(true, MutexName, out var createdNew);
            if (!createdNew)
            {
                ForwardArgsToRunningInstance(e.Args);
                Shutdown(0);
                return;
            }
            if (e.Args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase)))
            {
                ReleaseSingleInstanceMutex();
                Shutdown(0);
                return;
            }
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow();
        MainWindow = window;
        window.StartBackgroundServices(e.Args);

        if (!isScreenshot)
        {
            _ipcCts = new CancellationTokenSource();
            _ = ListenForCommandsAsync(window, _ipcCts.Token);
        }

        if (window.ShouldShowMainWindowOnStartup(e.Args))
        {
            window.ShowAndSelectFromArgs(e.Args);
        }
        else if (BeaconFix.Desktop.MainWindow.IsFlyoutArg(e.Args))
        {
            window.ShowWeatherFlyout();
        }
    }

    internal void ReleaseSingleInstanceMutex()
    {
        try { _ipcCts?.Cancel(); } catch { }
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        try { _instanceMutex?.Dispose(); } catch { }
        _instanceMutex = null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ReleaseSingleInstanceMutex();
        base.OnExit(e);
    }

    private static void ForwardArgsToRunningInstance(string[] args)
    {
        var payload = args.Length == 0 ? "--weather" : string.Join('\n', args);
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(800);
            var bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return;
        }
        catch
        {
            // Fall back to cmd.txt so an existing instance watching LocalAppData still receives it.
        }

        try
        {
            Directory.CreateDirectory(BeaconPaths.LocalAppData);
            var cmd = args.Any(a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase)) ? "quit"
                : args.Any(a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase)) ? "restart"
                : BeaconFix.Desktop.MainWindow.IsFlyoutArg(args) ? "flyout"
                : args.Any(a => a.Equals("--refresh", StringComparison.OrdinalIgnoreCase)) ? "refresh"
                : args.Any(a => BeaconFix.Desktop.MainWindow.IsTrayArg(a)) ? "tray"
                : "open";
            File.WriteAllText(BeaconPaths.CommandPath, cmd);
        }
        catch { /* best effort */ }
    }

    private async Task ListenForCommandsAsync(MainWindow window, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var payload = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                var args = payload.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                _ = Dispatcher.BeginInvoke(() => window.HandleExternalArgs(args));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                try { await Task.Delay(500, ct).ConfigureAwait(false); } catch { return; }
            }
        }
    }

    private static string SanitizeToken(string value)
    {
        var chars = value.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return chars.Length == 0 ? "Default" : new string(chars);
    }

    private static string GetCurrentDesktopName()
    {
        try
        {
            var hDesk = GetThreadDesktop(GetCurrentThreadId());
            if (hDesk == IntPtr.Zero) return "Default";
            const int UOI_NAME = 2;
            var buf = new byte[256];
            if (GetUserObjectInformation(hDesk, UOI_NAME, buf, buf.Length, out var needed) && needed > 2)
                return Encoding.Unicode.GetString(buf, 0, needed - 2);
        }
        catch { }
        return "Default";
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr hObj, int nIndex, byte[] pvInfo, int nLength, out int lpnLengthNeeded);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}
