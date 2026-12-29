using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SshTunnel;

/// <summary>
/// Blocks all outbound traffic that does not use the tunnel, with Windows Filtering Platform filters
/// in a dynamic session: Windows removes them when this process ends for any reason (Exit, taskkill,
/// crash, shutdown), so nothing is left on the system. Use from the UI thread only.
/// </summary>
static class KillSwitch
{
    static IntPtr _engine;

    public static bool Active => _engine != IntPtr.Zero;

    /// <summary>The server address allowed through. Reconnects reuse it because DNS is blocked then.</summary>
    public static IPAddress? ServerIp { get; private set; }

    const uint Permit = 0x1002, Block = 0x1001;
    const uint UInt8 = 1, UInt16 = 2, UInt32 = 3, ByteArray16 = 11, ByteBlob = 12, V4Mask = 0x100, V6Mask = 0x101;
    const uint Equal = 0, FlagsAllSet = 6;

    static readonly Guid ConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    static readonly Guid ConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    static readonly Guid AppId = new("d78e1e87-8644-4ea5-9437-d809ecefc971");
    static readonly Guid LocalAddress = new("d9ee00de-c1ef-4617-bfe3-ffd8f5a08957");
    static readonly Guid RemoteAddress = new("b235ae9a-1d64-49b8-a44c-5ff3d9095045");
    static readonly Guid LocalPort = new("0c1ba1af-5765-453f-af22-a8f791ac775b");
    static readonly Guid RemotePort = new("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    static readonly Guid Protocol = new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
    static readonly Guid Flags = new("632ce23b-5167-435c-86d7-e903684aa80c");

    public static void Enable(IPAddress serverIp, int serverPort, string singBoxPath)
    {
        if (Active) return;
        var memory = new List<IntPtr>(); // unmanaged copies, freed after the filters are added
        var appIds = new List<IntPtr>();
        var engine = IntPtr.Zero;
        try
        {
            var session = new Session { Flags = 1 }; // FWPM_SESSION_FLAG_DYNAMIC
            Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, ref session, out engine));
            Check(FwpmTransactionBegin0(engine, 0)); // all filters appear at once, or none

            var sublayer = new Sublayer
            {
                Key = Guid.NewGuid(),
                Display = new Display { Name = "SshTunnel kill switch" },
                Weight = 0x8000,
            };
            Check(FwpmSubLayerAdd0(engine, ref sublayer, IntPtr.Zero));

            // Inside the sublayer the matching filter with the highest weight wins.
            void Add(Guid layer, byte weight, uint action, params Condition[] conditions)
            {
                var filter = new Filter
                {
                    Display = new Display { Name = "SshTunnel kill switch" },
                    Layer = layer,
                    Sublayer = sublayer.Key,
                    Weight = new Value { Type = UInt8, Data = weight },
                    Count = (uint)conditions.Length,
                    Conditions = Copy(memory, conditions),
                    Action = action,
                };
                Check(FwpmFilterAdd0(engine, ref filter, IntPtr.Zero, out _));
            }

            Condition App(string path)
            {
                Check(FwpmGetAppIdFromFileName0(path, out var blob));
                appIds.Add(blob);
                return Make(AppId, ByteBlob, (ulong)blob);
            }

            var loopback = Make(Flags, UInt32, 1);
            loopback.Match = FlagsAllSet;
            var singBox = App(singBoxPath);
            var self = App(Environment.ProcessPath!);

            foreach (var layer in new[] { ConnectV4, ConnectV6 })
            {
                Add(layer, 15, Permit, singBox); // the SSH connection itself
                Add(layer, 14, Permit, loopback);
                Add(layer, 12, Block, Number(RemotePort, UInt16, 53)); // no DNS leak to the router
                Add(layer, 0, Block);
            }

            // Everything routed into TUN has the TUN address as its source. The adapter is new after
            // every reconnect, its address is not.
            Add(ConnectV4, 13, Permit, V4(LocalAddress, IPAddress.Parse(SingBoxConfig.TunAddress)));
            Add(ConnectV6, 13, Permit, V6(memory, LocalAddress, IPAddress.Parse(SingBoxConfig.TunAddress6)));

            // The buffer relay dials the server from this process.
            var v4 = serverIp.AddressFamily == AddressFamily.InterNetwork;
            Add(v4 ? ConnectV4 : ConnectV6, 13, Permit, self, Number(RemotePort, UInt16, (ushort)serverPort),
                v4 ? V4(RemoteAddress, serverIp) : V6(memory, RemoteAddress, serverIp));

            // Local network, multicast and DHCP stay usable.
            foreach (var (net, bits) in new[] { ("10.0.0.0", 8), ("172.16.0.0", 12), ("192.168.0.0", 16),
                                               ("169.254.0.0", 16), ("224.0.0.0", 4), ("255.255.255.255", 32) })
                Add(ConnectV4, 11, Permit, V4Net(memory, IPAddress.Parse(net), bits));
            foreach (var (net, bits) in new[] { ("fe80::", 10), ("ff00::", 8) })
                Add(ConnectV6, 11, Permit, V6Net(memory, IPAddress.Parse(net), bits));
            Add(ConnectV4, 11, Permit, Number(Protocol, UInt8, 17), Number(LocalPort, UInt16, 68),
                Number(RemotePort, UInt16, 67));

            Check(FwpmTransactionCommit0(engine));
            (_engine, ServerIp) = (engine, serverIp);
        }
        catch
        {
            if (engine != IntPtr.Zero) FwpmEngineClose0(engine); // also aborts the transaction
            throw;
        }
        finally
        {
            foreach (var p in memory) Marshal.FreeHGlobal(p);
            foreach (var id in appIds) { var p = id; FwpmFreeMemory0(ref p); }
        }
    }

    public static void Disable()
    {
        if (Active) FwpmEngineClose0(_engine); // ending the dynamic session deletes its filters
        _engine = IntPtr.Zero;
        ServerIp = null;
    }

    static void Check(uint error)
    {
        if (error != 0) throw new Win32Exception((int)error, $"Kill switch failed (0x{error:X8}).");
    }

    static Condition Make(Guid field, uint type, ulong data) =>
        new() { Field = field, Value = new Value { Type = type, Data = data } };

    static Condition Number(Guid field, uint type, uint value) => Make(field, type, value);

    static uint HostOrder(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    static Condition V4(Guid field, IPAddress ip) => Number(field, UInt32, HostOrder(ip));

    static Condition V4Net(List<IntPtr> memory, IPAddress net, int bits) => Make(RemoteAddress, V4Mask,
        (ulong)Copy(memory, new[] { HostOrder(net), uint.MaxValue << (32 - bits) }));

    static Condition V6(List<IntPtr> memory, Guid field, IPAddress ip) =>
        Make(field, ByteArray16, (ulong)Copy(memory, ip.GetAddressBytes()));

    static Condition V6Net(List<IntPtr> memory, IPAddress net, int bits) => Make(RemoteAddress, V6Mask,
        (ulong)Copy(memory, net.GetAddressBytes().Append((byte)bits).ToArray()));

    static IntPtr Copy<T>(List<IntPtr> memory, T[] items) where T : struct
    {
        if (items.Length == 0) return IntPtr.Zero;
        var size = Marshal.SizeOf<T>();
        var p = Marshal.AllocHGlobal(size * items.Length);
        memory.Add(p);
        for (var i = 0; i < items.Length; i++) Marshal.StructureToPtr(items[i], p + i * size, false);
        return p;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Display { public string? Name, Description; }

    [StructLayout(LayoutKind.Sequential)]
    struct Session
    {
        public Guid Key;
        public Display Display;
        public uint Flags, Timeout, ProcessId;
        public IntPtr Sid, UserName;
        public int KernelMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public uint Size; public IntPtr Data; }

    [StructLayout(LayoutKind.Sequential)]
    struct Sublayer
    {
        public Guid Key;
        public Display Display;
        public uint Flags;
        public IntPtr ProviderKey;
        public Blob ProviderData;
        public ushort Weight;
    }

    // FWP_VALUE0 / FWP_CONDITION_VALUE0: a type and a 8-byte union (number or pointer).
    [StructLayout(LayoutKind.Sequential)]
    struct Value { public uint Type; public ulong Data; }

    [StructLayout(LayoutKind.Sequential)]
    struct Condition
    {
        public Guid Field;
        public uint Match; // Equal unless set
        public Value Value; // nested: it starts on an 8-byte boundary
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Filter
    {
        public Guid Key;
        public Display Display;
        public uint Flags;
        public IntPtr ProviderKey;
        public Blob ProviderData;
        public Guid Layer, Sublayer;
        public Value Weight;
        public uint Count;
        public IntPtr Conditions;
        public uint Action;
        public Guid ActionKey;
        public ulong Context1, Context2;
        public IntPtr Reserved;
        public ulong Id;
        public Value EffectiveWeight;
    }

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    static extern uint FwpmEngineOpen0(string? server, uint authn, IntPtr identity, ref Session session, out IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmTransactionCommit0(IntPtr engine);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer sublayer, IntPtr sd);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr sd, out ulong id);
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    static extern uint FwpmGetAppIdFromFileName0(string path, out IntPtr appId);
    [DllImport("fwpuclnt.dll")] static extern void FwpmFreeMemory0(ref IntPtr p);
}
