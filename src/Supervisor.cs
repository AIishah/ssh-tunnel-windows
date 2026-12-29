using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace SshTunnel;

/// <summary>
/// Keeps the tunnel up: reconnects with backoff, after sleep and on network change, and picks the DNS server.
/// RunAsync must run on the UI thread; only the event handlers come from other threads.
/// </summary>
sealed class Supervisor(Profile profile, string singBoxPath) : IDisposable
{
    const int MaxAttempts = 100;
    DnsServer[] _servers = profile.NetworkDns ? [] : DnsServer.ParseList($"{profile.Dns},{profile.Dns2}");

    TunnelSession? _session;
    volatile TaskCompletionSource<string> _trigger = NewTrigger(); // "reconnect now" + reason
    volatile string _network = "";
    volatile bool _fatal; // retrying cannot help (and could get the client banned)
    int _dns;

    public event Action<string>? Log;
    public event Action<string?>? State; // null = connected

    static TaskCompletionSource<string> NewTrigger() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Failures after a successful connection are retried; with retryFirst (auto-connect) the first ones too.
    /// </summary>
    public async Task RunAsync(bool retryFirst, CancellationToken ct)
    {
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        var (attempt, retry) = (0, retryFirst);
        while (true)
        {
            while (Network().Length == 0) // offline time does not use up attempts
            {
                State?.Invoke("Waiting for network...");
                await Task.Delay(2000, ct);
            }
            State?.Invoke("Connecting...");
            var trigger = _trigger = NewTrigger();
            try
            {
                _network = Network();
                await ConnectAsync(trigger, ct);
                (attempt, retry) = (0, true);
                State?.Invoke(null);
                var reason = await WatchAsync(trigger.Task, ct);
                Log?.Invoke(reason);
            }
            catch (Exception e) when (retry && !_fatal && !ct.IsCancellationRequested)
            {
                Log?.Invoke($"Connection failed: {e.Message} {e.InnerException?.Message}");
            }
            Close();
            if (_fatal) throw new InvalidOperationException("Login or host key rejected; not retrying.");

            var wake = _trigger = NewTrigger();
            if (++attempt > MaxAttempts)
                throw new InvalidOperationException($"Gave up after {MaxAttempts} reconnect attempts.");
            var seconds = Math.Min(30, 1 << Math.Min(attempt - 1, 5)); // 1, 2, 4, 8, 16, 30...
            State?.Invoke($"Reconnecting {attempt}/{MaxAttempts} in {seconds}s...");
            if (await Task.WhenAny(wake.Task, Task.Delay(TimeSpan.FromSeconds(seconds), ct)) == wake.Task)
            {
                attempt = 0; // the network changed or the PC woke up: start over
                await Task.Delay(3000, ct);
            }
            ct.ThrowIfCancellationRequested();
        }
    }

    async Task ConnectAsync(TaskCompletionSource<string> trigger, CancellationToken ct)
    {
        // Read again on every connect: the network may have changed.
        if (profile.NetworkDns) (_servers, _dns) = (DnsServer.FromNetwork(), 0);
        await StartAsync(trigger, ct);
        var working = await FindDnsAsync(ct);
        if (working != _dns)
        {
            Log?.Invoke($"DNS {_servers[_dns].Text} did not answer; using {_servers[working].Text}.");
            _dns = working;
            Close();
            await StartAsync(trigger, ct);
        }
        HealthCheck.EnsureRoutedToTun();
        var ms = await HealthCheck.RunAsync(null, ct);
        ct.ThrowIfCancellationRequested();
        Log?.Invoke($"TUN check OK (204) in {ms} ms, DNS {_servers[_dns].Text}. " +
            (profile.SplitTunnel ? "Split tunneling is on." : "All traffic goes through SSH."));
    }

    /// <summary>The current DNS server if it answers, else the next one in the list that does.</summary>
    async Task<int> FindDnsAsync(CancellationToken ct)
    {
        var last = "";
        for (var i = 0; i < _servers.Length; i++)
        {
            var index = (_dns + i) % _servers.Length;
            try
            {
                await HealthCheck.DnsAsync(profile.LocalPort, _servers[index], ct);
                return index;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { last = e.Message; }
        }
        throw new InvalidOperationException(
            $"DNS did not answer through the server; set another DNS in Settings. {last}");
    }

    async Task StartAsync(TaskCompletionSource<string> trigger, CancellationToken ct)
    {
        var session = _session = new TunnelSession();
        session.Log += line =>
        {
            if (line.Contains("unable to authenticate") || line.Contains("host key mismatch")) _fatal = true;
            Log?.Invoke(line);
        };
        session.Crashed += () => trigger.TrySetResult("sing-box stopped unexpectedly.");
        await session.StartAsync(profile, singBoxPath, _servers[_dns], ct);
        var ms = await HealthCheck.RunAsync(profile.LocalPort, ct);
        ct.ThrowIfCancellationRequested();
        Log?.Invoke($"SSH check OK (204) in {ms} ms. Proxy: 127.0.0.1:{profile.LocalPort}");
    }

    /// <summary>Returns why the tunnel has to be rebuilt.</summary>
    async Task<string> WatchAsync(Task<string> trigger, CancellationToken ct)
    {
        var failures = 0;
        while (true)
        {
            var delay = Task.Delay(TimeSpan.FromSeconds(failures == 0 ? 20 : 5), ct);
            if (await Task.WhenAny(trigger, delay) == trigger) return await trigger;
            ct.ThrowIfCancellationRequested();
            try
            {
                await HealthCheck.RunAsync(profile.LocalPort, ct);
                await HealthCheck.DnsAsync(profile.LocalPort, _servers[_dns], ct);
                failures = 0;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                if (++failures == 2) return "Tunnel or DNS stopped responding.";
            }
        }
    }

    /// <summary>Physical networks only; our own TUN adapter must not trigger a reconnect.</summary>
    static string Network() => string.Join(";", NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.Name != "SshTunnel"
                    && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Select(n => (Nic: n, Ip: n.GetIPProperties()))
        .Where(x => x.Ip.GatewayAddresses.Count > 0 || x.Nic.NetworkInterfaceType == NetworkInterfaceType.Ppp)
        .Select(x => x.Nic.Id + ":" +
            string.Join(",", x.Ip.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString()).Order()) + ">" +
            string.Join(",", x.Ip.GatewayAddresses.Select(g => g.Address.ToString()).Order()))
        .Order());

    void OnNetworkChanged(object? sender, EventArgs e)
    {
        var now = Network();
        if (now == _network) return;
        _network = now;
        _trigger.TrySetResult("Network changed.");
    }

    void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) _trigger.TrySetResult("Resumed from sleep.");
    }

    void Close()
    {
        _session?.Dispose();
        _session = null;
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        Close();
    }
}
