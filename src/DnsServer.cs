using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SshTunnel;

/// <summary>
/// A DNS server reached from the exit server, through SSH: "10.0.0.1" or "tcp://10.0.0.1" is DNS over TCP,
/// "https://name-or-ip/dns-query" is DNS over HTTPS.
/// </summary>
sealed record DnsServer(bool Https, string Host, int Port, string Path, string Text, bool Direct = false)
{
    /// <summary>The DNS of the physical network, asked directly (plain UDP, outside the tunnel).</summary>
    public static DnsServer[] FromNetwork()
    {
        var ip = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.Name != "SshTunnel"
                        && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties())
            .Where(p => p.GatewayAddresses.Count > 0)
            .SelectMany(p => p.DnsAddresses)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? throw new InvalidOperationException("The network has no IPv4 DNS server.");
        return [new(false, ip.ToString(), 53, "", $"of the network ({ip})", Direct: true)];
    }

    /// <summary>Comma-separated list, tried in order; empty means Cloudflare.</summary>
    public static DnsServer[] ParseList(string list)
    {
        var items = list.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
        if (items.Length == 0) items = ["https://1.1.1.1/dns-query", "https://1.0.0.1/dns-query"];
        return items.Select(Parse).ToArray();
    }

    static DnsServer Parse(string text)
    {
        var address = text.Contains("://") ? text : "tcp://" + text;
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
        {
            var host = uri.Host.Trim('[', ']');
            if (uri.Scheme == "https")
                return new(true, host, uri.Port, uri.AbsolutePath == "/" ? "/dns-query" : uri.AbsolutePath, text);
            if (uri.Scheme == "tcp" && IPAddress.TryParse(host, out var ip) &&
                ip.AddressFamily == AddressFamily.InterNetwork)
                return new(false, host, uri.Port > 0 ? uri.Port : 53, "", text);
        }
        throw new FormatException($"Invalid DNS server \"{text}\". Use an IPv4 address or https://.../dns-query");
    }
}
