using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SshTunnel;

static class SingBoxConfig
{
    /// <summary>With "through", the scanned server is reached from the jump server (first hop).</summary>
    public static string BuildScan(string server, int port, string fakeHostKey, JumpServer? through = null,
        string jumpServer = "")
    {
        var target = new JsonObject
        {
            ["type"] = "ssh",
            ["tag"] = "ssh-out",
            ["server"] = server,
            ["server_port"] = port,
            ["user"] = "hostkey-scan",
            ["host_key"] = new JsonArray(fakeHostKey),
        };
        var outbounds = new JsonArray(target);
        if (through != null)
        {
            target["detour"] = "ssh-jump";
            outbounds.Add((JsonNode)Jump(through, jumpServer, through.Port));
        }
        return new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "info" },
            ["outbounds"] = outbounds,
        }.ToJsonString();
    }

    static JsonObject Jump(JumpServer j, string server, int port) => Ssh("ssh-jump", server, port,
        j.User, j.HostKey, j.UseKey, j.PrivateKey, j.Passphrase, j.Password);

    static JsonObject Ssh(string tag, string server, int port, string user, string hostKey,
        bool useKey, string privateKey, string passphrase, string password)
    {
        var ssh = new JsonObject
        {
            ["type"] = "ssh",
            ["tag"] = tag,
            ["server"] = server,
            ["server_port"] = port,
            ["user"] = user,
            ["host_key"] = new JsonArray(hostKey),
            ["host_key_algorithms"] = new JsonArray(HostKeys.Algorithms(hostKey).Select(a => (JsonNode)a!).ToArray()),
        };
        if (useKey)
        {
            var lines = privateKey.Replace("\r", "").Split('\n');
            ssh["private_key"] = new JsonArray(lines.Select(l => (JsonNode)l!).ToArray());
            if (passphrase.Length > 0) ssh["private_key_passphrase"] = passphrase;
        }
        else ssh["password"] = password;
        return ssh;
    }

    public const string TunAddress = "172.19.0.1";
    public const string TunAddress6 = "fdfe:dcba:9876::1";
    const string TunDns = "172.19.0.2";

    // Loopback-only API used to read the traffic totals.
    public static readonly int ApiPort = FreePort();
    public static readonly string ApiSecret = Guid.NewGuid().ToString("N");

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// TUN (all traffic) and local HTTP/SOCKS proxy -> SSH. "server" is where sing-box dials
    /// (the buffer relay when enabled); "serverIp" is the real server, which stays outside TUN.
    /// </summary>
    public static string Build(Profile p, string server, int serverPort, IPAddress serverIp, DnsServer dnsServer, int udpPort,
        string rulesDir)
    {
        // In a chain, "server" and "serverIp" are the jump server: the only hop this PC dials.
        var ssh = Ssh("ssh-out", p.Jump.Enabled ? p.Host : server, p.Jump.Enabled ? p.Port : serverPort,
            p.User, p.HostKey, p.UseKey, p.PrivateKey, p.Passphrase, p.Password);
        var outbounds = new JsonArray(ssh);
        if (p.Jump.Enabled)
        {
            ssh["detour"] = "ssh-jump"; // the name of p.Host is resolved by the jump server
            outbounds.Add((JsonNode)Jump(p.Jump, server, serverPort));
        }
        outbounds.Add((JsonNode)new JsonObject
        {
            // UDP goes to UdpGwBridge, which carries it to udpgw through SSH.
            ["type"] = "socks",
            ["tag"] = "udp-out",
            ["server"] = "127.0.0.1",
            ["server_port"] = udpPort,
        });

        var exclude = $"{serverIp}/{(serverIp.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32)}";

        var dns = new JsonObject
        {
            ["type"] = dnsServer.Direct ? "udp" : dnsServer.Https ? "https" : "tcp",
            ["tag"] = "dns",
            ["server"] = dnsServer.Host,
            ["server_port"] = dnsServer.Port,
        };
        if (!dnsServer.Direct) dns["detour"] = "ssh-out"; // else dialed on the physical network
        if (dnsServer.Https) dns["path"] = dnsServer.Path;

        var root = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "info", ["timestamp"] = true },
            ["experimental"] = new JsonObject
            {
                ["clash_api"] = new JsonObject
                {
                    ["external_controller"] = $"127.0.0.1:{ApiPort}",
                    ["secret"] = ApiSecret,
                },
            },
            ["dns"] = new JsonObject
            {
                // One server, through SSH unless the user chose the network's DNS; there is no silent fallback.
                ["servers"] = new JsonArray(dns),
                ["final"] = "dns",
                ["strategy"] = p.IPv6 ? "prefer_ipv4" : "ipv4_only",
            },
            ["inbounds"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "tun",
                    ["tag"] = "tun-in",
                    ["interface_name"] = "SshTunnel",
                    // The IPv6 address captures IPv6, which is then tunneled or rejected.
                    ["address"] = new JsonArray($"{TunAddress}/30", $"{TunAddress6}/126"),
                    ["auto_route"] = true,
                    ["strict_route"] = true,
                    ["dns_mode"] = "hijack",
                    ["dns_address"] = new JsonArray(TunDns), // IPv4 only
                    ["route_exclude_address"] = new JsonArray(exclude),
                },
                new JsonObject
                {
                    ["type"] = "mixed",
                    ["tag"] = "mixed-in",
                    ["listen"] = "127.0.0.1",
                    ["listen_port"] = p.LocalPort,
                }),
            ["outbounds"] = outbounds,
            ["route"] = new JsonObject
            {
                // Order matters: first match wins.
                ["rules"] = new JsonArray(
                    // TUN only: the DNS checks go through the local proxy and must reach the server they name.
                    new JsonObject { ["inbound"] = "tun-in", ["port"] = 53, ["action"] = "hijack-dns" },
                    new JsonObject
                    {
                        ["network"] = new JsonArray("icmp"), // neither SSH nor udpgw can carry it
                        ["action"] = "reject",
                        ["no_drop"] = true,
                    },
                    new JsonObject { ["network"] = new JsonArray("udp"), ["outbound"] = "udp-out" }),
                ["final"] = "ssh-out",
                ["auto_detect_interface"] = true, // sing-box's own sockets must not loop into TUN
            },
        };
        if (!p.IPv6)
            root["route"]!["rules"]!.AsArray().Insert(0,
                new JsonObject { ["ip_version"] = 6, ["action"] = "reject", ["no_drop"] = true });
        if (p.SplitTunnel) SplitRules.Apply(root, p, rulesDir);
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
