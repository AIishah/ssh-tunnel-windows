using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SshTunnel;

static class HealthCheck
{
    public const string Url = "https://cp.cloudflare.com/generate_204";

    /// <summary>
    /// Returns the round-trip time in ms; throws when the tunnel does not work.
    /// Without a proxy port the request uses the system network, i.e. TUN and tunnel DNS.
    /// </summary>
    public static async Task<long> RunAsync(int? proxyPort, CancellationToken ct, string url = Url,
        HttpStatusCode expected = HttpStatusCode.NoContent)
    {
        using var handler = new SocketsHttpHandler
        {
            Proxy = proxyPort is null ? null : new WebProxy($"http://127.0.0.1:{proxyPort}"),
            UseProxy = proxyPort is not null,
            AllowAutoRedirect = false,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        var watch = Stopwatch.StartNew();
        using var response = await http.GetAsync(url, ct);
        if (response.StatusCode != expected)
            throw new HttpRequestException($"Health check returned {(int)response.StatusCode}, expected {(int)expected}.");
        return watch.ElapsedMilliseconds;
    }

    /// <summary>Asks the DNS server for example.com through the proxy, i.e. over SSH.</summary>
    public static async Task DnsAsync(int proxyPort, DnsServer dns, CancellationToken ct)
    {
        if (dns.Direct) return; // not reachable through the proxy; the TUN check covers it
        const string query = "AAABAAABAAAAAAAAB2V4YW1wbGUDY29tAAABAAE";
        if (dns.Https)
        {
            var host = dns.Host.Contains(':') ? $"[{dns.Host}]" : dns.Host;
            await RunAsync(proxyPort, ct, $"https://{host}:{dns.Port}{dns.Path}?dns={query}", HttpStatusCode.OK);
            return;
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, proxyPort, limit.Token);
        var stream = tcp.GetStream();
        var target = $"{dns.Host}:{dns.Port}";
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n\r\n"), limit.Token);
        var reply = new StringBuilder();
        var one = new byte[1];
        while (!reply.ToString().EndsWith("\r\n\r\n") && reply.Length < 1024)
        {
            await stream.ReadExactlyAsync(one, limit.Token);
            reply.Append((char)one[0]);
        }
        if (!reply.ToString().Contains(" 200")) throw new IOException("Proxy refused the DNS connection.");
        var message = Convert.FromBase64String(query + "=");
        await stream.WriteAsync((byte[])[0, (byte)message.Length, .. message], limit.Token);
        var answer = new byte[6]; // length(2) id(2) flags(2)
        await stream.ReadExactlyAsync(answer, limit.Token);
        if ((answer[5] & 15) != 0) throw new IOException($"DNS server returned error {answer[5] & 15}.");
    }

    /// <summary>Without this, a direct request could succeed outside TUN and look healthy.</summary>
    public static void EnsureRoutedToTun()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Connect("1.0.0.1", 443); // sends nothing; only asks the OS which route it would use
        var local = ((IPEndPoint)socket.LocalEndPoint!).Address.ToString();
        if (local != SingBoxConfig.TunAddress)
            throw new InvalidOperationException($"Traffic is not routed to TUN (source address {local}).");
    }
}
