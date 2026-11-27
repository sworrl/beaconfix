using System.Runtime.InteropServices;
using Microsoft.Windows.Widgets.Providers;

namespace BeaconFix.Widget;

public static class Program
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [MTAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--cards")
        {
            // Developer aid: render every size from the current snapshot to JSON files.
            var outDir = args.Length > 1 ? args[1] : "cards";
            var snapshotPath = args.Length > 2 ? args[2] : BeaconFix.Core.BeaconPaths.SnapshotPath;
            var snapshot = BeaconFix.Core.WidgetSnapshot.Read(snapshotPath);
            Directory.CreateDirectory(outDir);
            foreach (var size in new[] { "small", "medium", "large" })
                File.WriteAllText(Path.Combine(outDir, $"card-{size}.json"), WidgetCards.Build(snapshot, size));
            return;
        }

        if (args.Length == 0 || args[0] != "-RegisterProcessAsComServer")
        {
            // Protocol activations (beaconfix:, weather:, msnweather:) or normal launches
            // enter here; forward them to BeaconFix.Desktop.exe.
            var desktopArg = ResolveActivationArgument(args);
            WidgetProvider.LaunchDesktop(desktopArg);
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        using var manager = RegistrationManager<WidgetProvider>.RegisterProvider();
        try
        {
            var existing = WidgetManager.GetDefault().GetWidgetIds();
            WidgetProvider.Log($"Provider registered; {existing?.Length ?? 0} existing widget(s).");
        }
        catch (Exception ex)
        {
            WidgetProvider.Log("WidgetManager unavailable at startup: " + ex.Message);
        }

        if (GetConsoleWindow() != IntPtr.Zero)
        {
            Console.WriteLine("BeaconFix widget provider running. Press ENTER to exit.");
            Console.ReadLine();
        }
        else
        {
            using var disposed = manager.GetDisposedEvent();
            disposed.WaitOne();
        }
    }

    private static string ResolveActivationArgument(string[] args)
    {
        var raw = string.Join(' ', args);
        try
        {
            var activated = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activated.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.Protocol &&
                activated.Data is Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs proto &&
                proto.Uri is not null)
            {
                raw = proto.Uri.OriginalString;
            }
        }
        catch
        {
            // Fall back to command-line arguments if packaged activation context is unavailable.
        }

        if (raw.Contains("tray", StringComparison.OrdinalIgnoreCase)) return "--tray";
        if (raw.Contains("flyout", StringComparison.OrdinalIgnoreCase)) return "--flyout";
        if (raw.Contains("radar", StringComparison.OrdinalIgnoreCase)) return "--radar";
        if (raw.Contains("refresh", StringComparison.OrdinalIgnoreCase)) return "--tray --refresh";
        return "--weather";
    }
}
