using System.Diagnostics;

namespace BeaconFix.Core;

public sealed record RgbaImage(int Width, int Height, byte[] Pixels);

public interface IRadarImageDecoder
{
    RgbaImage? Decode(byte[] encoded);
}

/// <summary>
/// Owns the live weather state and the RainViewer nowcast analysis. The desktop UI and the
/// Widgets-board snapshot both read from one instance so they can never disagree.
/// </summary>
public sealed class WeatherService : IDisposable
{
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly IRadarImageDecoder? _decoder;
    private readonly Func<CancellationToken, Task<(double Lat, double Lon, double Accuracy, string Source)?>>? _locationProvider;
    private readonly Func<BeaconState?, bool, CancellationToken, Task<BeaconState?>>? _stateResolver;
    private CancellationTokenSource? _loop;
    private Task? _loopTask;
    private long _lastWeatherFetch;
    private long _lastNowcastFetch;
    private bool _forceRelocate;
    private bool _onlineBusy;

    public DateTime LastLoopHeartbeatUtc { get; private set; } = DateTime.UtcNow;

    public DesktopSettings Settings { get; }
    public BeaconState? State { get; private set; }
    public Forecast? Forecast { get; private set; }
    public NwrWeather? Nwr { get; private set; }
    public AirQuality? AirQuality { get; private set; }
    public List<WeatherAlert> Alerts { get; private set; } = [];
    public MinutelyOutlook? Minutely { get; private set; }
    public RainSummary? Rain { get; private set; }
    public RadarMosaic? Mosaic { get; private set; }
    public List<RadarFrame> RadarFrames { get; private set; } = [];
    public Motion Motion { get; private set; } = new();
    public List<Nowcast.MotionVector> Field { get; private set; } = [];
    public ArrivalResult? Arrival { get; private set; }
    public RainViewerCatalog? RadarCatalog { get; private set; }
    public string ForecastError { get; private set; } = "";
    public string NwrError { get; private set; } = "";
    public string AlertsError { get; private set; } = "";
    public string NowcastError { get; private set; } = "";
    public long LastSnapshotWrite { get; private set; }

    public event Action? Updated;

    public WeatherService(DesktopSettings settings, IRadarImageDecoder? decoder = null,
        Func<CancellationToken, Task<(double Lat, double Lon, double Accuracy, string Source)?>>? locationProvider = null,
        Func<BeaconState?, bool, CancellationToken, Task<BeaconState?>>? stateResolver = null)
    {
        Settings = settings;
        _decoder = decoder;
        _locationProvider = locationProvider;
        _stateResolver = stateResolver;
    }

    public void InvalidateLocation() => _forceRelocate = true;

    public bool HasFix => State is { HasFix: true };

    public void Start()
    {
        if (_loop is not null && _loopTask is { IsCompleted: false }) return;
        Stop();
        LastLoopHeartbeatUtc = DateTime.UtcNow;
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"), $"{DateTimeOffset.Now:O} WeatherService.Start{Environment.NewLine}"); } catch { }
        _loop = new CancellationTokenSource();
        _loopTask = Task.Run(() => LoopAsync(_loop.Token));
    }

    public void EnsureRunning()
    {
        if (_loop is null || _loopTask is null || _loopTask.IsCompleted || (DateTime.UtcNow - LastLoopHeartbeatUtc) > TimeSpan.FromMinutes(3))
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"), $"{DateTimeOffset.Now:O} WeatherService watchdog restarting loop{Environment.NewLine}"); } catch { }
            Start();
        }
    }

    public void Stop()
    {
        _loop?.Cancel();
        try { _loopTask?.Wait(TimeSpan.FromSeconds(2)); } catch { /* shutdown */ }
        _loop?.Dispose();
        _loop = null;
        _loopTask = null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"), $"{DateTimeOffset.Now:O} Loop start{Environment.NewLine}"); } catch { }
        while (!ct.IsCancellationRequested)
        {
            LastLoopHeartbeatUtc = DateTime.UtcNow;
            try
            {
                await RefreshCoreAsync(waitForGate: false, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                ForecastError = ex.Message;
                try
                {
                    Directory.CreateDirectory(BeaconPaths.LocalAppData);
                    File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"),
                        $"{DateTimeOffset.Now:O} refresh failed (local={BeaconPaths.LocalAppData}): {ex.GetType().Name}: {ex.Message}{Environment.NewLine}");
                }
                catch { /* diagnostics only */ }
                RaiseUpdated();
            }
            LastLoopHeartbeatUtc = DateTime.UtcNow;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }
    }

    public Task RefreshAsync(CancellationToken ct = default)
        => RefreshCoreAsync(waitForGate: false, ct);

    private async Task RefreshCoreAsync(bool waitForGate, CancellationToken ct)
    {
        var acquired = waitForGate
            ? await _refreshGate.WaitAsync(TimeSpan.FromSeconds(4), ct).ConfigureAwait(false)
            : await _refreshGate.WaitAsync(0, ct).ConfigureAwait(false);
        if (!acquired) return;

        try
        {
            LastLoopHeartbeatUtc = DateTime.UtcNow;
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "beaconfix-app.log"), $"{DateTimeOffset.Now:O} Refresh start{Environment.NewLine}"); } catch { }
            (double Lat, double Lon, bool Valid) prevCoords = State is { HasFix: true } p ? (p.Lat, p.Lon, true) : (0.0, 0.0, false);
            var diskState = BeaconState.ReadBest(out _);
            var forceRelocate = _forceRelocate;
            _forceRelocate = false;

            var maxFreshAge = TimeSpan.FromMinutes(Math.Max(2, Settings.AutoLocateMinutes));
            var stateFresh = !forceRelocate &&
                             diskState is { HasFix: true } &&
                             DateTimeOffset.UtcNow - diskState.ReadAt < maxFreshAge;

            if (stateFresh)
            {
                State = diskState;
            }
            else if (_stateResolver is not null)
            {
                try
                {
                    using var locCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    locCts.CancelAfter(TimeSpan.FromSeconds(14));
                    var resolved = await _stateResolver(diskState ?? State, forceRelocate, locCts.Token).ConfigureAwait(false);
                    State = resolved ?? diskState ?? State;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    State ??= diskState;
                }
            }
            else
            {
                State = diskState;
                if (!stateFresh && _locationProvider is not null)
                {
                    try
                    {
                        using var locCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        locCts.CancelAfter(TimeSpan.FromSeconds(6));
                        var fix = await _locationProvider(locCts.Token).ConfigureAwait(false);
                        if (fix is { } device)
                            State = BeaconState.FromFix(device.Lat, device.Lon, device.Accuracy, device.Source, State);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        // Keep existing State if location lookup timed out.
                    }
                }
            }

            if (State is null || !State.HasFix)
            {
                RaiseUpdated();
                return;
            }

            // Force an immediate weather + radar fetch whenever the resolved position moved > 1.5 km
            if (prevCoords.Valid && Locations.DistanceKm(prevCoords.Lat, prevCoords.Lon, State.Lat, State.Lon) > 1.5)
            {
                _lastWeatherFetch = 0;
                _lastNowcastFetch = 0;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var hasWeather = Forecast is not null || Nwr is not null;
            var weatherDue = !hasWeather || _lastWeatherFetch == 0 || now - _lastWeatherFetch >= Math.Max(5, Settings.RefreshMinutes) * 60_000L;
            if (weatherDue)
            {
                await RefreshWeatherAsync(State, ct).ConfigureAwait(false);
                if (Forecast is not null || Nwr is not null)
                    _lastWeatherFetch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await WriteSnapshotAsync(ct).ConfigureAwait(false);
                RaiseUpdated();
            }

            var nowAfterWeather = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (Settings.NowcastEnabled && (RadarFrames.Count == 0 || _lastNowcastFetch == 0 || nowAfterWeather - _lastNowcastFetch >= Math.Max(2, Settings.NowcastMinutes) * 60_000L))
            {
                using var nowcastCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                nowcastCts.CancelAfter(TimeSpan.FromSeconds(18));
                await RefreshNowcastAsync(State, ct, nowcastCts.Token).ConfigureAwait(false);
                // Throttle retries to 2 min even if RainViewer is temporarily down so we don't hammer tiles every 30s.
                _lastNowcastFetch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }

            await WriteSnapshotAsync(ct).ConfigureAwait(false);
            RaiseUpdated();
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>Manual refresh from the UI: bypass the forecast and radar throttles.</summary>
    public async Task ForceRefreshAsync(CancellationToken ct = default)
    {
        _forceRelocate = true;
        _lastWeatherFetch = 0;
        _lastNowcastFetch = 0;
        await RefreshCoreAsync(waitForGate: true, ct).ConfigureAwait(false);
    }

    private async Task RefreshWeatherAsync(BeaconState state, CancellationToken ct)
    {
        if (Settings.WeatherSource == 2)
        {
            Nwr = await FetchNwrSafeAsync(ct).ConfigureAwait(false);
            Forecast = null;
            ForecastError = Nwr is null ? "NOAA Weather Radio feed unavailable" : "";
            return;
        }

        if (Settings.WeatherSource == 1)
        {
            Nwr = null;
            NwrError = "";
            using var onlineOnlyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            onlineOnlyCts.CancelAfter(TimeSpan.FromSeconds(14));
            await FetchOnlineSourcesAsync(state, ct, onlineOnlyCts.Token).ConfigureAwait(false);
            return;
        }

        // Auto mode (0): query local SpectraNode NWR only when physically at the home/RV LAN,
        // so a traveling laptop never polls an unreachable LAN IP or mixes remote radio readings
        // into local weather.
        var queryLocalNwr = LanHttp.IsDirectlyOnHomeLan() || state.Stats.AtHome;
        var nwrTask = queryLocalNwr ? FetchNwrSafeAsync(ct) : Task.FromResult<NwrWeather?>(null);
        using var onlineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        onlineCts.CancelAfter(TimeSpan.FromSeconds(14));
        var onlineTask = FetchOnlineSourcesAsync(state, ct, onlineCts.Token);

        await Task.WhenAll(nwrTask, onlineTask).ConfigureAwait(false);
        Nwr = await nwrTask.ConfigureAwait(false);
    }

    private async Task<NwrWeather?> FetchNwrSafeAsync(CancellationToken ct)
    {
        try
        {
            using var nwrCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            nwrCts.CancelAfter(TimeSpan.FromSeconds(5));
            var nwr = await SpectraNodeWeather.GetAsync(Settings.SpectraNodeUrl, nwrCts.Token).ConfigureAwait(false);
            NwrError = nwr.Error;
            return !nwr.HasData && nwr.Error.Length > 0 ? null : nwr;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            NwrError = ex.Message;
            return Nwr;
        }
    }

    private async Task FetchOnlineSourcesAsync(BeaconState state, CancellationToken loopCt, CancellationToken reqCt)
    {
        if (_onlineBusy) return;
        _onlineBusy = true;
        try
        {
            var forecastTask = WeatherApi.GetForecastAsync(state.Lat, state.Lon, Settings, reqCt);
            var alertsTask = Settings.AlertsEnabled
                ? WeatherApi.GetAlertsAsync(state.Lat, state.Lon, reqCt)
                : Task.FromResult(new List<WeatherAlert>());
            var aqiTask = Settings.AirQualityEnabled
                ? WeatherApi.GetAirQualityAsync(state.Lat, state.Lon, reqCt)
                : null;
            var minutelyTask = Settings.NowcastEnabled
                ? WeatherApi.GetMinutelyAsync(state.Lat, state.Lon, reqCt)
                : null;

            try
            {
                Forecast = await forecastTask.ConfigureAwait(false);
                ForecastError = "";
            }
            catch (Exception ex) when (!loopCt.IsCancellationRequested)
            {
                ForecastError = ex is OperationCanceledException ? "Weather request timed out" : ex.Message;
            }

            if (Settings.AlertsEnabled)
            {
                try { Alerts = await alertsTask.ConfigureAwait(false); AlertsError = ""; }
                catch (Exception ex) when (!loopCt.IsCancellationRequested)
                {
                    AlertsError = ex is OperationCanceledException ? "Alerts request timed out" : ex.Message;
                }
            }
            else
            {
                Alerts = [];
                AlertsError = "";
            }

            if (aqiTask is not null)
            {
                try { AirQuality = await aqiTask.ConfigureAwait(false); }
                catch { /* AQI is additive; keep the last value */ }
            }

            if (minutelyTask is not null)
            {
                try
                {
                    Minutely = await minutelyTask.ConfigureAwait(false);
                    if (Arrival is null && Minutely is not null)
                    {
                        Rain = Nowcast.Summarize(null, Minutely, Settings.Units, Settings.Clock24, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    }
                }
                catch { /* radar still works */ }
            }
        }
        finally
        {
            _onlineBusy = false;
        }
    }

    public static bool ShouldSkipOnlineRadar(int weatherSource, Forecast? forecast, NwrWeather? nwr)
        => weatherSource == 2 || (forecast is not { Loaded: true } && nwr is { HasData: true });

    private async Task RefreshNowcastAsync(BeaconState state, CancellationToken loopCt, CancellationToken reqCt)
    {
        if (_decoder is null || !Settings.NowcastEnabled) return;
        if (ShouldSkipOnlineRadar(Settings.WeatherSource, Forecast, Nwr))
        {
            NowcastError = "Offline: NOAA Weather Radio has no radar";
            return;
        }
        try
        {
            var catalog = await WeatherApi.GetRainViewerCatalogAsync(reqCt).ConfigureAwait(false);
            if (catalog.Past.Count == 0) { NowcastError = "No radar frames"; return; }
            var mosaic = Nowcast.MosaicFor(state.Lat, state.Lon, Settings.NowcastZoom, 3);
            var frames = new List<RadarFrame>();
            var analysisCount = Math.Min(4, catalog.Past.Count);
            var start = Math.Max(0, catalog.Past.Count - Math.Max(6, analysisCount));
            for (var i = start; i < catalog.Past.Count; i++)
                frames.Add(new RadarFrame { Time = catalog.Past[i].Time, Path = catalog.Past[i].Path, Kind = "past" });
            foreach (var f in catalog.Nowcast)
                frames.Add(new RadarFrame { Time = f.Time, Path = f.Path, Kind = "nowcast" });

            double frameSec = Nowcast.FrameSecDefault;
            if (catalog.Past.Count >= 2) frameSec = Math.Max(60, catalog.Past[^1].Time - catalog.Past[^2].Time);

            var gridFactor = 2;
            foreach (var frame in frames)
            {
                reqCt.ThrowIfCancellationRequested();
                var canvas = new byte[mosaic.Size * mosaic.Size * 4];
                var okTiles = 0;
                foreach (var tile in mosaic.Tiles)
                {
                    if (!tile.Valid) continue;
                    if (reqCt.IsCancellationRequested) break;
                    try
                    {
                        var url = Nowcast.RainViewerTileUrl(catalog.Host, frame.Path, mosaic.Z, tile.X, tile.Y, false);
                        var bytes = await WeatherApi.GetBytesAsync(url, reqCt).ConfigureAwait(false);
                        var image = _decoder.Decode(bytes);
                        if (image is null || image.Width != Nowcast.Tile || image.Height != Nowcast.Tile) continue;
                        Blit(canvas, mosaic.Size, image, tile.Col * Nowcast.Tile, tile.Row * Nowcast.Tile);
                        okTiles++;
                    }
                    catch when (!loopCt.IsCancellationRequested)
                    {
                        // One failed/timed-out tile must not abort the frame or kill LoopAsync.
                    }
                }
                if (okTiles == 0) continue;
                var grid = Nowcast.GridFromImageData(canvas, mosaic.Size, mosaic.Size, gridFactor);
                grid.Tiles = okTiles;
                frame.Grid = grid;
            }

            var past = frames.Where(f => f.Kind == "past" && f.Grid is not null).ToList();
            var nowcast = frames.Where(f => f.Kind == "nowcast" && f.Grid is not null).ToList();
            if (past.Count == 0) { NowcastError = "No radar tiles"; return; }

            var pairs = new List<Motion>();
            var p0 = Math.Max(1, past.Count - analysisCount + 1);
            for (var p = p0; p < past.Count; p++)
                pairs.Add(Nowcast.EstimateMotion(past[p - 1].Grid!, past[p].Grid!, Math.Max(5, Settings.RainThreshold - 10), 5, 14));
            Motion = Nowcast.CombineMotion(pairs);
            var latest = past[^1];
            var previous = past.Count >= 2 ? past[^2] : null;
            Field = previous is null ? [] : Nowcast.MotionField(previous.Grid!, latest.Grid!, Motion, BlockSize(Settings.ArrowDensity), Math.Max(5, Settings.RainThreshold - 10), 5);
            var mppGrid = mosaic.Mpp * gridFactor;
            var loc = (mosaic.Px / gridFactor, mosaic.Py / gridFactor);
            Arrival = Nowcast.Arrival(past, nowcast, loc, mppGrid, Motion, frameSec, Settings.RainThreshold, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
            Arrival.Covered = latest.Grid!.Cover;
            Rain = Nowcast.Summarize(Arrival, Minutely, Settings.Units, Settings.Clock24, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Mosaic = mosaic;
            RadarFrames = frames;
            RadarCatalog = catalog;
            NowcastError = "";
            _lastNowcastFetch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        catch (OperationCanceledException) when (loopCt.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            NowcastError = ex is OperationCanceledException ? "Radar request timed out" : ex.Message;
            if (Rain is null) Rain = Nowcast.Summarize(null, Minutely, Settings.Units, Settings.Clock24, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
    }

    public static int BlockSize(int density) => density == 0 ? 48 : density == 2 ? 24 : 32;

    private static void Blit(byte[] canvas, int canvasWidth, RgbaImage image, int x, int y)
    {
        for (var row = 0; row < image.Height; row++)
        {
            var src = row * image.Width * 4;
            var dst = ((y + row) * canvasWidth + x) * 4;
            Buffer.BlockCopy(image.Pixels, src, canvas, dst, image.Width * 4);
        }
    }

    public WidgetSnapshot BuildSnapshot()
    {
        var state = State ?? BeaconState.ReadBest(out _) ?? new BeaconState();
        return SnapshotBuilder.Build(state, Forecast, AirQuality, Alerts, Rain, Settings, ForecastError, _lastNowcastFetch, Nwr);
    }

    public async Task WriteSnapshotAsync(CancellationToken ct = default)
    {
        try
        {
            var snapshot = BuildSnapshot();
            var path = BeaconPaths.SnapshotPath;
            var json = snapshot.ToJson();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllTextAsync(temp, json, ct).ConfigureAwait(false);
            File.Move(temp, path, true);
            await File.WriteAllTextAsync(path + ".stamp", snapshot.Generated.ToString(), ct).ConfigureAwait(false);
            LastSnapshotWrite = snapshot.Generated;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine("snapshot write failed: " + ex.Message);
        }
    }

    public void RaiseUpdated() => Updated?.Invoke();

    public void Dispose() => Stop();
}


