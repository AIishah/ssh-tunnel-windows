using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SshTunnel;

static partial class HostKeys
{
    /// <summary>
    /// Runs sing-box once with a random pinned key: the handshake fails before authentication
    /// and the error names the key the server really sent. No password or key is included.
    /// </summary>
    public static async Task<string> ScanAsync(string singBoxPath, string host, int port, CancellationToken ct,
        JumpServer? through = null, string jumpServer = "")
    {
        var found = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastLine = "";
        using var process = new SingBoxProcess();
        process.Log += line =>
        {
            lastLine = line;
            var match = Mismatch().Match(line);
            if (match.Success) found.TrySetResult($"{match.Groups[1].Value} {match.Groups[2].Value}");
        };
        process.Exited += () => found.TrySetResult(null);
        await process.StartAsync(singBoxPath, SingBoxConfig.BuildScan(host, port, RandomKey(), through, jumpServer),
            "tools", "connect", "-o", "ssh-out", "192.0.2.1:80");
        return await found.Task.WaitAsync(TimeSpan.FromSeconds(20), ct)
               ?? throw new InvalidOperationException("Could not read the host key: " + lastLine);
    }

    static string RandomKey()
    {
        byte[] header = [0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 32];
        byte[] blob = [.. header, .. RandomNumberGenerator.GetBytes(32)];
        return "ssh-ed25519 " + Convert.ToBase64String(blob);
    }

    [GeneratedRegex(@"host key mismatch, server send (\S+) ([A-Za-z0-9+/=]+)")]
    private static partial Regex Mismatch();

    public static string Fingerprint(string hostKey) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(hostKey.Split(' ')[1]))).TrimEnd('=');

    /// <summary>Signature algorithms to negotiate so the server presents the pinned key.</summary>
    public static string[] Algorithms(string hostKey)
    {
        var type = hostKey.Split(' ')[0];
        return type == "ssh-rsa" ? ["rsa-sha2-512", "rsa-sha2-256"] : [type];
    }
}
