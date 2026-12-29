using System.Diagnostics;
using System.Text;

namespace SshTunnel;

/// <summary>Runs sing-box. The config (with secrets) goes through stdin and never touches disk.</summary>
sealed class SingBoxProcess : IDisposable
{
    static readonly JobObject? Job = OperatingSystem.IsWindows() ? new JobObject() : null;
    Process? _process;
    bool _stopping;

    public event Action<string>? Log;
    public event Action? Exited;   // only when it stops by itself

    public async Task StartAsync(string exePath, string config, params string[] command)
    {
        if (!File.Exists(exePath)) throw new FileNotFoundException("sing-box not found: " + exePath);
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
        };
        if (command.Length == 0) command = ["run"];
        foreach (var a in command.Concat(["--disable-color", "-c", "stdin"])) psi.ArgumentList.Add(a);

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) Log?.Invoke(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) Log?.Invoke(e.Data); };
        process.Exited += (_, _) =>
        {
            if (_stopping) return;
            process.WaitForExit(); // flush the remaining log lines first
            Exited?.Invoke();
        };
        _stopping = false;
        process.Start();
        _process = process;
        Job?.Add(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.StandardInput.WriteAsync(config);
        process.StandardInput.Close();
    }

    public void Dispose()
    {
        _stopping = true;
        if (_process == null) return;
        try { if (!_process.HasExited) { _process.Kill(); _process.WaitForExit(3000); } }
        catch (InvalidOperationException) { } // already gone
        _process.Dispose();
        _process = null;
    }
}
