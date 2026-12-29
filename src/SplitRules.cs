using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace SshTunnel;

/// <summary>Destinations that go out directly, outside the SSH tunnel.</summary>
static class SplitRules
{
    /// <summary>Entries separated by new lines, spaces or commas. "*.site.com" and URLs are accepted.</summary>
    public static (List<string> Domains, List<string> Cidrs) Parse(string list)
    {
        var domains = new List<string>();
        var cidrs = new List<string>();
        foreach (var raw in list.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var text = raw;
            if (text.Contains("://") && Uri.TryCreate(text, UriKind.Absolute, out var uri)) text = uri.Host.Trim('[', ']');

            var parts = text.Split('/');
            if (IPAddress.TryParse(parts[0], out var ip))
            {
                var max = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                var bits = max;
                if (parts.Length > 2 || parts.Length == 2 && (!int.TryParse(parts[1], out bits) || bits < 1 || bits > max))
                    throw Invalid(raw);
                cidrs.Add($"{ip}/{bits}");
                continue;
            }

            if (text.StartsWith("*.")) text = text[2..];
            var suffix = text.StartsWith('.');
            try { text = new IdnMapping().GetAscii(text.Trim('.')).ToLowerInvariant(); }
            catch (ArgumentException) { throw Invalid(raw); }
            if (Uri.CheckHostName(text) != UriHostNameType.Dns) throw Invalid(raw);
            domains.Add(suffix ? "." + text : text);
        }
        return (domains, cidrs);
    }

    static FormatException Invalid(string entry) => new($"Invalid entry \"{entry}\". Use a domain, IP or CIDR range.");

    public static void Apply(JsonObject root, Profile p, string rulesDir)
    {
        var (domains, cidrs) = Parse(p.BypassList);
        var sets = new List<string>();
        if (p.BypassIran)
        {
            domains.Add(".ir");
            domains.Add(".xn--mgba3a4f16a"); // .ایران
            sets.AddRange(["geosite-ir", "geoip-ir"]);
        }

        static JsonArray Array(IEnumerable<string> items) => new(items.Select(i => (JsonNode)i!).ToArray());

        var route = root["route"]!.AsObject();
        var rules = route["rules"]!.AsArray();

        // Must come before the catch-all UDP rule, which is the last one.
        void Route(string key, List<string> values)
        {
            if (values.Count > 0)
                rules.Insert(rules.Count - 1, (JsonNode)new JsonObject { [key] = Array(values), ["outbound"] = "direct" });
        }
        Route("domain_suffix", domains);
        Route("ip_cidr", cidrs);
        Route("rule_set", sets);
        // TUN only sees IP addresses; sniffing reads the domain from TLS/HTTP/QUIC.
        rules.Insert(0, (JsonNode)new JsonObject { ["action"] = "sniff" });

        root["outbounds"]!.AsArray().Add((JsonNode)new JsonObject
        {
            ["type"] = "direct",
            ["tag"] = "direct",
            ["domain_resolver"] = "dns-direct",
        });

        if (sets.Count > 0)
            route["rule_set"] = new JsonArray(sets.Select(tag => (JsonNode)new JsonObject
            {
                ["type"] = "local",
                ["tag"] = tag,
                ["format"] = "binary",
                ["path"] = Path.Combine(rulesDir, tag + ".srs"),
            }).ToArray());

        // Names that go direct are also resolved direct, so CDNs answer with a nearby (domestic) address.
        var dns = root["dns"]!.AsObject();
        var network = DnsServer.FromNetwork()[0];
        dns["servers"]!.AsArray().Add((JsonNode)new JsonObject
        {
            ["type"] = "udp",
            ["tag"] = "dns-direct",
            ["server"] = network.Host,
            ["server_port"] = network.Port,
        });
        var dnsRules = new JsonArray();
        if (domains.Count > 0)
            dnsRules.Add((JsonNode)new JsonObject { ["domain_suffix"] = Array(domains), ["server"] = "dns-direct" });
        if (p.BypassIran)
            dnsRules.Add((JsonNode)new JsonObject { ["rule_set"] = Array(["geosite-ir"]), ["server"] = "dns-direct" });
        dns["rules"] = dnsRules;
    }
}
