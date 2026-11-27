using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Windows.Widgets.Providers;
using BeaconFix.Core;

namespace BeaconFix.Widget;

[ComVisible(true)]
[ComDefaultInterface(typeof(IWidgetProvider))]
[Guid("B7E3C0D5-4A2F-4F8B-9C61-6E0A3D2F1A77")]
public sealed class WidgetProvider : IWidgetProvider
{
    private sealed class WidgetState
    {
        public required string Id { get; init; }
        public required string DefinitionId { get; init; }
        public string Size { get; set; } = "medium";
        public bool Active { get; set; }
    }

    private static readonly Dictionary<string, WidgetState> Instances = [];
    private static readonly object Gate = new();
    private static readonly Timer RefreshTimer = new(_ => UpdateAllActive(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
    private static readonly string LogPath = Path.Combine(BeaconPaths.LocalAppData, "widget.log");
    private static FileSystemWatcher? _watcher;
    private static Timer? _debounce;

    public WidgetProvider()
    {
        Recover();
        StartWatcher();
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(BeaconPaths.LocalAppData);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break widget activation.
        }
    }

    private static void Recover()
    {
        try
        {
            var manager = WidgetManager.GetDefault();
            var infos = manager.GetWidgetInfos();
            if (infos is null) return;
            foreach (var info in infos)
            {
                var context = info.WidgetContext;
                if (context is null) continue;
                lock (Gate)
                {
                    if (!Instances.ContainsKey(context.Id))
                    {
                        Instances[context.Id] = new WidgetState
                        {
                            Id = context.Id,
                            DefinitionId = context.DefinitionId,
                            Size = context.Size.ToString().ToLowerInvariant(),
                        };
                    }
                }
            }
            Log($"Recovered {InfosSafe().Length} widget instance(s).");
        }
        catch (Exception ex)
        {
            Log("Recover failed: " + ex.Message);
        }
    }

    private static string[] InfosSafe()
    {
        try { return WidgetManager.GetDefault().GetWidgetIds() ?? []; }
        catch { return []; }
    }

    private static void StartWatcher()
    {
        if (_watcher is not null) return;
        try
        {
            Directory.CreateDirectory(BeaconPaths.LocalAppData);
            _watcher = new FileSystemWatcher(BeaconPaths.LocalAppData, "widget.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += (_, _) => ScheduleUpdate();
            _watcher.Created += (_, _) => ScheduleUpdate();
            _watcher.Renamed += (_, _) => ScheduleUpdate();
        }
        catch (Exception ex)
        {
            Log("Snapshot watcher failed: " + ex.Message);
        }
    }

    private static void ScheduleUpdate()
    {
        _debounce?.Dispose();
        _debounce = new Timer(_ => UpdateAllActive(), null, 700, Timeout.Infinite);
    }

    public void CreateWidget(WidgetContext widgetContext)
    {
        var state = new WidgetState
        {
            Id = widgetContext.Id,
            DefinitionId = widgetContext.DefinitionId,
            Size = widgetContext.Size.ToString().ToLowerInvariant(),
            Active = true,
        };
        lock (Gate) Instances[state.Id] = state;
        Log($"CreateWidget {state.Id} ({state.DefinitionId}, {state.Size})");
        Push(state);
    }

    public void DeleteWidget(string widgetId, string customState)
    {
        lock (Gate) Instances.Remove(widgetId);
        Log($"DeleteWidget {widgetId}");
    }

    public void Activate(WidgetContext widgetContext)
    {
        WidgetState? state;
        lock (Gate) Instances.TryGetValue(widgetContext.Id, out state);
        if (state is null)
        {
            state = new WidgetState
            {
                Id = widgetContext.Id,
                DefinitionId = widgetContext.DefinitionId,
                Size = widgetContext.Size.ToString().ToLowerInvariant(),
            };
            lock (Gate) Instances[state.Id] = state;
        }
        state.Active = true;
        state.Size = widgetContext.Size.ToString().ToLowerInvariant();
        Push(state);
    }

    public void Deactivate(string widgetId)
    {
        lock (Gate)
        {
            if (Instances.TryGetValue(widgetId, out var state)) state.Active = false;
        }
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        var context = contextChangedArgs.WidgetContext;
        lock (Gate)
        {
            if (Instances.TryGetValue(context.Id, out var state))
            {
                state.Size = context.Size.ToString().ToLowerInvariant();
                Push(state);
            }
        }
    }

    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
    {
        var id = actionInvokedArgs.WidgetContext.Id;
        var verb = actionInvokedArgs.Verb ?? "";
        Log($"Action {verb} on {id}");
        WidgetState? state;
        lock (Gate) Instances.TryGetValue(id, out state);
        switch (verb)
        {
            case "refresh":
                WriteCommand("refresh");
                if (state is not null) Push(state);
                break;
            case "open":
                WriteCommand("open");
                LaunchDesktop("--weather");
                break;
        }
    }

    private static void UpdateAllActive()
    {
        List<WidgetState> active;
        lock (Gate) active = Instances.Values.Where(s => s.Active).ToList();
        foreach (var state in active)
        {
            try { Push(state); }
            catch (Exception ex) { Log("Push failed: " + ex.Message); }
        }
    }

    private static void Push(WidgetState state)
    {
        var snapshot = WidgetSnapshot.Read(BeaconPaths.SnapshotPath);
        var template = WidgetCards.Build(snapshot, state.Size);
        var options = new WidgetUpdateRequestOptions(state.Id)
        {
            Template = template,
            Data = "{}",
            CustomState = snapshot is null ? "waiting" : snapshot.Generated.ToString(),
            IsPlaceholderContent = snapshot is null,
        };
        WidgetManager.GetDefault().UpdateWidget(options);
    }

    private static void WriteCommand(string command)
    {
        try
        {
            Directory.CreateDirectory(BeaconPaths.LocalAppData);
            File.WriteAllText(BeaconPaths.CommandPath, command);
        }
        catch { /* try remaining channels */ }

        foreach (var path in BeaconPaths.CommandCandidates())
        {
            if (string.Equals(path, BeaconPaths.CommandPath, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, command);
            }
            catch
            {
                // Try the next command channel.
            }
        }
    }

    internal static void LaunchDesktop(string arguments = "--weather")
    {
        var candidates = new[]
        {
            Path.Combine(BeaconPaths.LocalAppData, "BeaconFix.Desktop.exe"),
            Path.Combine(AppContext.BaseDirectory, "BeaconFix.Desktop.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BeaconFix", "BeaconFix.Desktop.exe"),
        };
        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                Process.Start(new ProcessStartInfo(candidate, arguments) { UseShellExecute = true });
                return;
            }
            catch (Exception ex)
            {
                Log("Launch failed: " + ex.Message);
            }
        }
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/sworrl/beaconfix") { UseShellExecute = true });
        }
        catch
        {
            // Nothing else to do from a widget action.
        }
    }
}
