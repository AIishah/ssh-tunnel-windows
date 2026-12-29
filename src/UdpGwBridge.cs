using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SshTunnel;

/// <summary>
/// Local SOCKS5 server for UDP only. sing-box sends UDP here; it is forwarded to badvpn-udpgw
/// on the server over one TCP stream that goes through the local proxy, i.e. through SSH.
/// </summary>
static class UdpGwBridge
{
    const int ServerPort = 7300;    // udpgw listen port on the SSH server (127.0.0.1)
    const byte KeepAlive = 1, Rebind = 2, Ipv6 = 8;

    sealed record Flow(UdpClient Local, IPEndPoint App, IPEndPoint Target)
    {
        public long Used;
    }

    static readonly Dictionary<ushort, Flow> Flows = new(); // by udpgw connection id; also the lock
    static readonly SemaphoreSlim Gate = new(1, 1);         // guards the udpgw stream
    static TcpListener? _listener;
    static NetworkStream? _server;
    static int _proxyPort;

    /// <summary>Starts the server once and returns its port.</summary>
    public static int Start(int proxyPort)
    {
        _proxyPort = proxyPort;
        if (_listener == null)
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _ = Task.Run(AcceptAsync);
            _ = Task.Run(KeepAliveAsync);
        }
        return ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    static async Task AcceptAsync()
    {
        while (true)
        {
            var client = await _listener!.AcceptTcpClientAsync();
            _ = AssociateAsync(client);
        }
    }

    /// <summary>One SOCKS5 UDP ASSOCIATE; it lives as long as its TCP control connection.</summary>
    static async Task AssociateAsync(TcpClient control)
    {
        UdpClient? local = null;
        try
        {
            using var connection = control;
            var s = control.GetStream();
            var head = new byte[262];
            await s.ReadExactlyAsync(head.AsMemory(0, 2));
            await s.ReadExactlyAsync(head.AsMemory(0, head[1]));
            await s.WriteAsync(new byte[] { 5, 0 });
            await s.ReadExactlyAsync(head.AsMemory(0, 4));
            if (head[1] != 3) return; // only UDP ASSOCIATE
            var rest = head[3] == 1 ? 6 : head[3] == 4 ? 18 : 0;
            if (rest == 0) return;
            await s.ReadExactlyAsync(head.AsMemory(0, rest));

            local = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)local.Client.LocalEndPoint!).Port;
            await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port });
            _ = FromAppAsync(local);
            while (await s.ReadAsync(head) > 0) { }
        }
        catch (Exception) { } // sing-box closed or restarted
        finally
        {
            if (local != null)
            {
                lock (Flows)
                    foreach (var id in Flows.Where(f => f.Value.Local == local).Select(f => f.Key).ToList())
                        Flows.Remove(id);
                local.Dispose();
            }
        }
    }

    static async Task FromAppAsync(UdpClient local)
    {
        while (true)
        {
            UdpReceiveResult got;
            try { got = await local.ReceiveAsync(); }
            catch (SocketException) { continue; }
            catch (ObjectDisposedException) { return; }

            // SOCKS5 UDP header: 0 0 frag atyp ip(4 or 16) port(2). Domain names are not used here.
            var d = got.Buffer;
            if (d.Length < 10 || d[2] != 0 || (d[3] != 1 && d[3] != 4)) continue;
            var size = d[3] == 1 ? 4 : 16;
            if (d.Length < 6 + size) continue;
            var target = new IPEndPoint(new IPAddress(d.AsSpan(4, size)),
                BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4 + size)));
            try { await SendAsync(local, got.RemoteEndPoint, target, d.AsMemory(6 + size)); }
            catch (Exception) { } // UDP may be lost; the next packet reconnects
        }
    }

    static async Task SendAsync(UdpClient local, IPEndPoint app, IPEndPoint target, ReadOnlyMemory<byte> data)
    {
        if (data.Length > 32000) return;
        await Gate.WaitAsync();
        try
        {
            _server ??= await ConnectAsync();
            ushort id;
            byte flags = 0;
            lock (Flows)
            {
                id = Flows.FirstOrDefault(f => f.Value.Local == local && f.Value.Target.Equals(target)).Key;
                if (id == 0)
                {
                    // A free id, or the one that was idle longest.
                    id = Flows.Count < 250
                        ? (ushort)Enumerable.Range(1, 250).First(i => !Flows.ContainsKey((ushort)i))
                        : Flows.MinBy(f => f.Value.Used).Key;
                    Flows[id] = new Flow(local, app, target);
                    flags = Rebind;
                }
                Flows[id].Used = Environment.TickCount64;
            }

            // length(LE) | flags | id(LE) | ip(4 or 16) | port(BE) | payload
            var size = 4;
            if (target.AddressFamily == AddressFamily.InterNetworkV6) (size, flags) = (16, (byte)(flags | Ipv6));
            var packet = new byte[7 + size + data.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(packet, (ushort)(packet.Length - 2));
            packet[2] = flags;
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(3), id);
            target.Address.TryWriteBytes(packet.AsSpan(5), out _);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5 + size), (ushort)target.Port);
            data.Span.CopyTo(packet.AsSpan(7 + size));
            await WriteAsync(packet);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Call only while holding Gate.</summary>
    static async Task WriteAsync(byte[] packet)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await _server!.WriteAsync(packet, limit.Token); }
        catch { _server?.Dispose(); _server = null; throw; }
    }

    static async Task<NetworkStream> ConnectAsync()
    {
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await tcp.ConnectAsync(IPAddress.Loopback, _proxyPort, limit.Token);
            var stream = tcp.GetStream();
            var request = $"CONNECT 127.0.0.1:{ServerPort} HTTP/1.1\r\nHost: 127.0.0.1:{ServerPort}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request), limit.Token);
            var reply = new StringBuilder();
            var one = new byte[1];
            while (!reply.ToString().EndsWith("\r\n\r\n") && reply.Length < 1024)
            {
                await stream.ReadExactlyAsync(one, limit.Token);
                reply.Append((char)one[0]);
            }
            if (!reply.ToString().Contains(" 200")) throw new IOException("Proxy refused the udpgw connection.");
            lock (Flows) Flows.Clear(); // a new udpgw session knows no ids
            _ = FromServerAsync(stream);
            return stream;
        }
        catch { tcp.Dispose(); throw; }
    }

    static async Task FromServerAsync(NetworkStream stream)
    {
        var size = new byte[2];
        try
        {
            while (true)
            {
                await stream.ReadExactlyAsync(size);
                var body = new byte[BinaryPrimitives.ReadUInt16LittleEndian(size)];
                await stream.ReadExactlyAsync(body);
                if (body.Length < 9 || (body[0] & KeepAlive) != 0) continue;
                var ipv6 = (body[0] & Ipv6) != 0;
                if (ipv6 && body.Length < 21) continue;

                Flow? flow;
                lock (Flows) Flows.TryGetValue(BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(1)), out flow);
                if (flow == null) continue;

                // body: flags id(2) ip(4 or 16) port(2) payload  ->  SOCKS5 UDP reply
                var reply = new byte[1 + body.Length]; // the header is one byte longer than udpgw's
                reply[3] = (byte)(ipv6 ? 4 : 1);
                body.AsSpan(3).CopyTo(reply.AsSpan(4));
                try { await flow.Local.SendAsync(reply, flow.App); }
                catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
            }
        }
        catch (Exception) // tunnel dropped; reconnect on the next packet
        {
            await Gate.WaitAsync();
            if (_server == stream) _server = null;
            Gate.Release();
            stream.Dispose();
        }
    }

    static async Task KeepAliveAsync()
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            await Gate.WaitAsync();
            try { if (_server != null) await WriteAsync(new byte[] { 3, 0, KeepAlive, 0, 0 }); }
            catch (Exception) { }
            finally { Gate.Release(); }
        }
    }
}
