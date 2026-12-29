using System.Net;
using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SshTunnel;

sealed class TunnelSession : IDisposable
{
    readonly SingBoxProcess _singBox = new();
    BufferRelay? _relay;

    public event Action<string>? Log;
    public event Action? Crashed;

    public async Task StartAsync(Profile p, string singBoxPath, DnsServer dnsServer, CancellationToken ct)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _singBox.Log += line =>
        {
            if (line.Contains("sing-box started")) started.TrySetResult();
            // With TUN every connection of the system is logged; keep those lines out of the UI.
            if (!line.Contains(" INFO [")) Log?.Invoke(line);
        };
        _singBox.Exited += () =>
        {
            started.TrySetException(new InvalidOperationException("sing-box exited during startup."));
            Crashed?.Invoke();
        };

        // Otherwise a program already on this port could pass the health check in our place.
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Any(e => e.Port == p.LocalPort))
            throw new InvalidOperationException($"Local port {p.LocalPort} is already in use.");

        // The first hop is the only server this PC connects to.
        var (host, hostPort) = p.Jump.Enabled ? (p.Jump.Host, p.Jump.Port) : (p.Host, p.Port);
        var ip = KillSwitch.ServerIp ?? await ResolveAsync(host, ct);
        ct.ThrowIfCancellationRequested(); // Disconnect may have just released the kill switch
        if (p.KillSwitch) KillSwitch.Enable(ip, hostPort, singBoxPath);
        var (server, port) = (ip.ToString(), hostPort);
        if (p.CustomBuffers)
        {
            _relay = new BufferRelay(new IPEndPoint(ip, hostPort), p.SendBuffer, p.ReceiveBuffer);
            (server, port) = ("127.0.0.1", _relay.Port);
            Log?.Invoke($"Socket buffers: send={p.SendBuffer}, receive={p.ReceiveBuffer}");
        }
        var udpPort = UdpGwBridge.Start(p.LocalPort);
        await _singBox.StartAsync(singBoxPath, SingBoxConfig.Build(p, server, port, ip, dnsServer, udpPort,
            Path.GetDirectoryName(singBoxPath)!));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), ct); // creating TUN takes a while
        FlushDns(); // drop answers cached before the tunnel
    }

    /// <summary>Resolved once, before the tunnel exists (stage 2 keeps this IP outside TUN).</summary>
    public static async Task<IPAddress> ResolveAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        var all = await Dns.GetHostAddressesAsync(host, ct);
        return all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.First();
    }

    public void Dispose()
    {
        _singBox.Dispose(); // Windows removes the TUN adapter, its routes and DNS with the process
        _relay?.Dispose();
        FlushDns();
    }

    static void FlushDns()
    {
        if (OperatingSystem.IsWindows()) DnsFlushResolverCache();
    }

    [DllImport("dnsapi.dll")]
    static extern bool DnsFlushResolverCache();
}
