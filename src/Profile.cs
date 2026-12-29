namespace SshTunnel;

/// <summary>Connection settings in clear text; only ever held in memory.</summary>
public sealed class Profile
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string User { get; set; } = "";
    public bool UseKey { get; set; }
    public string Password { get; set; } = "";
    public string PrivateKey { get; set; } = "";   // file content, not a path
    public string Passphrase { get; set; } = "";
    public string HostKey { get; set; } = "";      // "ssh-ed25519 AAAA..."
    public string HostKeyOwner { get; set; } = ""; // "host:port" the key belongs to
    public int LocalPort { get; set; } = 2080;
    public bool CustomBuffers { get; set; }
    public bool KillSwitch { get; set; }
    public bool IPv6 { get; set; } // off: IPv6 is captured and rejected
    public string Dns { get; set; } = ""; // primary; see DnsServer
    public string Dns2 { get; set; } = ""; // backup; both empty: Cloudflare
    public bool NetworkDns { get; set; }   // use the local network's DNS, outside the tunnel
    public bool SplitTunnel { get; set; }  // some destinations skip the tunnel; see SplitRules
    public bool BypassIran { get; set; } = true;
    public string BypassList { get; set; } = ""; // domains, IPs or CIDR ranges
    public JumpServer Jump { get; set; } = new(); // chain: this PC -> Jump -> Host

    /// <summary>What HostKey belongs to; an address can mean another machine behind a jump server.</summary>
    public string KeyOwner() => Jump.Enabled ? $"{Host}:{Port} via {Jump.Host}:{Jump.Port}" : $"{Host}:{Port}";
    public int SendBuffer { get; set; } = 16384;
    public int ReceiveBuffer { get; set; } = 32768;
}

public sealed class JumpServer
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 22;
    public string User { get; set; } = "";
    public bool UseKey { get; set; }
    public string Password { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public string Passphrase { get; set; } = "";
    public string HostKey { get; set; } = "";
    public string HostKeyOwner { get; set; } = "";
}
