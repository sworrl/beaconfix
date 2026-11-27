using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Text.Json;

namespace BeaconFix.Core;

/// <summary>
/// HTTP client that keeps working when local LAN DNS names do not resolve. The real host name
/// is kept in the URI (so TLS SNI and virtual hosts match); only the TCP connection is
/// routed to an optional local override in %LOCALAPPDATA%\BeaconFix\lan-hosts.json.
/// </summary>
public static class LanHttp
{
    private sealed class LanHostsConfig
    {
        public string HomeSubnet { get; set; } = "";
        public Dictionary<string, string> Hosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly Lazy<LanHostsConfig> Config = new(LoadConfig);

    private static LanHostsConfig LoadConfig()
    {
        try
        {
            var path = Path.Combine(BeaconPaths.LocalAppData, "lan-hosts.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var cfg = new LanHostsConfig();
                if (doc.RootElement.TryGetProperty("homeSubnet", out var sub) && sub.ValueKind == JsonValueKind.String)
                    cfg.HomeSubnet = (sub.GetString() ?? "").Trim();
                if (doc.RootElement.TryGetProperty("hosts", out var hosts) && hosts.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in hosts.EnumerateObject())
                    {
                        if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                            cfg.Hosts[p.Name] = p.Value.GetString()!.Trim();
                    }
                }
                return cfg;
            }
        }
        catch { /* optional local override file */ }
        return new LanHostsConfig();
    }

    /// <summary>
    /// True only when a physical Wi-Fi or Ethernet interface (not a WireGuard/VPN tunnel)
    /// is directly attached to the configured home/RV subnet prefix in lan-hosts.json.
    /// </summary>
    public static bool IsDirectlyOnHomeLan()
    {
        var prefix = Config.Value.HomeSubnet;
        if (prefix.Length == 0) return false;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
                    continue;
                var desc = nic.Description ?? "";
                var name = nic.Name ?? "";
                if (desc.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Split", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.PrefixLength >= 32) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith(prefix, StringComparison.Ordinal))
                        return true;
                }
            }
        }
        catch { /* best effort */ }
        return false;
    }

    public static HttpClient Create(TimeSpan? timeout = null, string? tlsHost = null)
    {
        var onHomeLan = IsDirectlyOnHomeLan();
        var knownHosts = Config.Value.Hosts;
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = onHomeLan ? TimeSpan.FromSeconds(3.5) : TimeSpan.FromSeconds(1.2),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 4,
            ConnectCallback = async (context, ct) =>
            {
                var host = context.DnsEndPoint.Host;
                var port = context.DnsEndPoint.Port;
                if (knownHosts.TryGetValue(host, out var ip))
                    return await ConnectAsync(ip, port, ct).ConfigureAwait(false);

                IPAddress[] addresses;
                try { addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false); }
                catch { throw new HttpRequestException($"Cannot resolve {host}"); }
                if (addresses.Length == 0) throw new HttpRequestException($"Cannot resolve {host}");
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(new IPEndPoint(addresses[0], port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            },
        };
        handler.SslOptions = new SslClientAuthenticationOptions
        {
            TargetHost = tlsHost,
            // Only bypass default chain validation when talking to a local override in lan-hosts.json.
            RemoteCertificateValidationCallback = (sender, _, _, sslPolicyErrors) =>
                sslPolicyErrors == SslPolicyErrors.None ||
                (sender is SslStream ssl && knownHosts.ContainsKey(ssl.TargetHostName)),
        };
        var client = new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BeaconFix/3.13 (Windows)");
        return client;
    }

    private static async Task<Stream> ConnectAsync(string address, int port, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(address), port), ct).ConfigureAwait(false);
        return new NetworkStream(socket, ownsSocket: true);
    }

    public static string NormalizeBase(string? baseUrl, string fallback)
    {
        var value = (baseUrl ?? "").Trim();
        if (value.Length == 0) value = fallback;
        if (!value.Contains("://", StringComparison.Ordinal)) value = "https://" + value;
        return value.TrimEnd('/');
    }
}
