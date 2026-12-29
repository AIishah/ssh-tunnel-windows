using System.Diagnostics;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace SshTunnel;

sealed class MainForm : Form
{
    readonly TextBox _host = Box(), _user = Box(), _password = Box(), _passphrase = Box();
    readonly TextBox _port = Box(), _localPort = Box(), _sendBuffer = Box(), _receiveBuffer = Box();
    readonly RadioButton _usePassword = new() { Text = "Password" }, _useKey = new() { Text = "Private key" };
    readonly CheckBox _buffers = new() { Text = "Custom socket buffers" };
    readonly CheckBox _killSwitch = new() { Text = "Kill switch" };
    readonly CheckBox _ipv6 = new() { Text = "IPv6" };
    readonly RoundButton _connect = Btn("Connect", Theme.Accent), _ping = Btn("Ping", Theme.Button);
    readonly RoundButton _loadKey = Btn("Load key...", Theme.Button), _forget = Btn("Forget host key", Theme.Button);
    readonly RoundButton _chain = Btn("Chain: off", Theme.Button), _dns = Btn("", Theme.Button);
    readonly RoundButton _split = Btn("", Theme.Button);
    readonly Label _keyState = Text_("", 9F, Theme.Soft);
    readonly Label _status = Text_("Disconnected", 14F, Theme.Text), _time = Text_("00:00:00", 10F, Theme.Soft);
    readonly Label _name = Text_("", 12F, Theme.Text), _detail = Text_("", 9F, Theme.Soft);
    readonly Label _down = Text_("↓ 0 KB/s", 10F, Theme.Accent), _up = Text_("↑ 0 KB/s", 10F, Theme.Up);
    readonly TrafficGraph _graph = new();
    FlagView _flag = null!;
    readonly CardPanel _home = new(glow: true);
    readonly Panel[] _pages = { new(), new(), new() };
    readonly RoundButton[] _tabs = { Btn("Home", Theme.Card), Btn("Settings", Theme.Card), Btn("Log", Theme.Card) };
    readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Soft, Font = new Font("Consolas", 8.5F) };
    (long Down, long Up) _last = (-1, -1);
    static readonly HttpClient Api = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
    bool _polling;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    readonly Stopwatch _uptime = new();
    bool _pinging;

    readonly Icon _iconOn = LoadIcon("app.ico"), _iconOff = LoadIcon("off.ico");
    readonly Icon _trayOn = LoadIcon("app.ico", SystemInformation.SmallIconSize), _trayOff = LoadIcon("off.ico", SystemInformation.SmallIconSize);
    readonly NotifyIcon _tray = new() { Text = "SSH Tunnel - Disconnected", Visible = true };
    readonly bool _startInTray;
    bool _started, _exit;

    Profile _profile = new();
    Supervisor? _supervisor;
    CancellationTokenSource? _cts;

    static string SingBoxPath => Path.Combine(AppContext.BaseDirectory, "core", "sing-box.exe");

    public MainForm(bool startInTray)
    {
        _startInTray = startInTray;
        Text = "SSH Tunnel";
        Font = new Font("Segoe UI", 9.5F);
        AutoScaleMode = AutoScaleMode.None; // sizes are scaled with Theme.S
        ClientSize = new Size(Theme.S(400), Theme.S(646));
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Opacity = 0; // until the first paint, see OnShown
        BuildLayout();

        _useKey.CheckedChanged += (_, _) => UpdateEnabled();
        _buffers.CheckedChanged += (_, _) => UpdateEnabled();
        _loadKey.Click += (_, _) => LoadKey();
        _forget.Click += (_, _) => Safe(() =>
        {
            _profile.HostKey = _profile.HostKeyOwner = "";
            SettingsStore.Save(_profile);
            Write("Saved host key removed.");
        });
        _chain.Click += (_, _) => Safe(() =>
        {
            using var dialog = new ChainDialog(_profile.Jump);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            ReadProfile(); // keep what was typed on the Settings tab
            SettingsStore.Save(_profile);
            ShowChain();
            SetStatus("Disconnected", Theme.Text);
        });
        _dns.Click += (_, _) => Safe(() =>
        {
            using var dialog = new DnsDialog(_profile);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            ReadProfile(); // keep what was typed on the Settings tab
            SettingsStore.Save(_profile);
            ShowDns();
        });
        _split.Click += (_, _) => Safe(() =>
        {
            using var dialog = new SplitDialog(_profile);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            ReadProfile(); // keep what was typed on the Settings tab
            SettingsStore.Save(_profile);
            ShowSplit();
        });
        _connect.Click += async (_, _) => await ToggleAsync();
        _ping.Click += async (_, _) => await PingAsync(fromTray: false);
        _timer.Tick += (_, _) => Tick();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowWindow());
        var toggle = menu.Items.Add("Connect", null, async (_, _) => await ToggleAsync());
        var ping = menu.Items.Add("Ping", null, async (_, _) => await PingAsync(fromTray: true));
        menu.Items.Add("Exit", null, (_, _) => Exit());
        menu.Opening += (_, _) =>
        {
            toggle.Text = _cts == null ? "Connect" : "Disconnect";
            ping.Enabled = _ping.Enabled; // only while connected
        };
        _tray.ContextMenuStrip = menu;
        Icon = _iconOff;
        _tray.Icon = _trayOff;
        _tray.DoubleClick += (_, _) => ShowWindow();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing && !_exit) { e.Cancel = true; Hide(); return; }
            Disconnect();
            _tray.Visible = false;
        };

        Safe(() => _profile = SettingsStore.Load());
        ShowProfile();
    }

    // Application.Run shows the form; with --tray keep it hidden but create the handle for BeginInvoke.
    protected override void SetVisibleCore(bool value)
    {
        if (!_started)
        {
            _started = true;
            if (!IsHandleCreated) CreateHandle();
            if (_startInTray) value = false;
            BeginInvoke(AutoConnect);
        }
        base.SetVisibleCore(value);
    }

    // Windows shows a white window before the controls are drawn; reveal it only afterwards.
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Refresh();
        Opacity = 1;
        Activate(); // the splash closed just before
    }

    /// <summary>Connects on startup when nothing needs to be asked (host key already trusted).</summary>
    void AutoConnect()
    {
        if (_profile.Host.Length > 0 && _profile.User.Length > 0 && _profile.HostKey.Length > 0 &&
            _profile.HostKeyOwner == _profile.KeyOwner() &&
            (_profile.UseKey ? _profile.PrivateKey : _profile.Password).Length > 0 &&
            (!_profile.Jump.Enabled || _profile.Jump.HostKey.Length > 0 &&
                _profile.Jump.HostKeyOwner == $"{_profile.Jump.Host}:{_profile.Jump.Port}"))
            _ = ConnectAsync(auto: true);
    }

    async Task ToggleAsync()
    {
        if (_cts == null) await ConnectAsync(auto: false); else Disconnect();
    }

    /// <summary>HTTP ping through the local proxy, i.e. over SSH (new TCP + TLS each time).</summary>
    async Task PingAsync(bool fromTray)
    {
        if (_cts is not { } cts || _pinging) return;
        _pinging = true;
        _ping.Enabled = false;
        _ping.Text = "Pinging...";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        string result;
        try { result = $"Ping: {await HealthCheck.RunAsync(_profile.LocalPort, limit.Token)} ms"; }
        catch (OperationCanceledException) { result = "Ping: timeout (5 s)"; }
        catch (Exception e) { result = "Ping failed: " + e.Message; }
        _pinging = false;
        if (_cts != cts) return; // disconnected meanwhile
        _ping.Enabled = _tray.Icon == _trayOn;
        _ping.Text = result.StartsWith("Ping failed") ? "Ping failed (see Log)" : result;
        Write(result);
        if (fromTray) _tray.ShowBalloonTip(3000, "SSH Tunnel", result, ToolTipIcon.Info);
    }

    public void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void Exit()
    {
        _exit = true;
        Disconnect();
        _tray.Visible = false;
        Application.Exit();
    }

    static Icon LoadIcon(string name, Size? size = null)
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream(name)!;
        return size is { } s ? new Icon(stream, s) : new Icon(stream);
    }

    void SetState(string text, bool connected)
    {
        SetStatus(text, connected ? Theme.Accent : text == "Disconnected" ? Theme.Text : Theme.Busy);
        _connect.Text = _cts == null ? "Connect" : "Disconnect";
        _connect.BackColor = _cts == null ? Theme.Accent : Theme.Danger;
        Icon = connected ? _iconOn : _iconOff;
        _tray.Icon = connected ? _trayOn : _trayOff;
        _ping.Enabled = connected && !_pinging;
        _tray.Text = "SSH Tunnel - " + (connected ? "Connected" : text);
    }

    static TextBox Box() => new() { BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text };

    static RoundButton Btn(string text, Color back) => new() { Text = text, BackColor = back };

    static Label Text_(string text, float size, Color color) =>
        new() { Text = text, ForeColor = color, Font = new Font("Segoe UI", size), AutoEllipsis = true, UseMnemonic = false };

    static T Put<T>(Control parent, T control, int x, int y, int w, int h) where T : Control
    {
        control.SetBounds(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h));
        parent.Controls.Add(control);
        return control;
    }

    static void Input(Control card, TextBox box, int x, int y, int w)
    {
        var frame = Put(card, new CardPanel(8, Theme.Input), x, y, w, 30);
        box.SetBounds(Theme.S(10), (frame.Height - box.PreferredHeight) / 2, frame.Width - Theme.S(20), box.PreferredHeight);
        frame.Controls.Add(box);
    }

    CardPanel Section(string title, int y, int height)
    {
        var card = Put(_pages[1], new CardPanel(), 16, y, 368, height);
        Put(card, Text_(title, 11F, Theme.Accent), 16, 10, 150, 24);
        return card;
    }

    static void Caption(Control card, string text, int y) => Put(card, Text_(text, 9.5F, Theme.Soft), 16, y + 6, 108, 22);

    void BuildLayout()
    {
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            Put(this, _tabs[i], 16 + i * 124, 12, 120, 34).Click += (_, _) => ShowPage(index);
            Put(this, _pages[i], 0, 58, 400, 558);
        }

        // Home
        var home = _pages[0];
        _status.TextAlign = _time.TextAlign = ContentAlignment.MiddleCenter;
        Put(home, _status, 0, 0, 400, 30);
        Put(home, _time, 0, 30, 400, 22);
        Put(home, _home, 16, 62, 368, 488);
        _flag = Put(_home, new FlagView(new Icon(_iconOn, 64, 64).ToBitmap()), 20, 20, 60, 50);
        _flag.Loaded += UpdateDetail;
        Put(_home, _name, 92, 20, 256, 26);
        Put(_home, _detail, 92, 47, 256, 22);
        _name.BackColor = _detail.BackColor = Color.Transparent; // let the card shade show through
        Put(_home, _connect, 20, 90, 328, 48);
        Put(_home, _ping, 20, 148, 328, 38);
        Put(_home, _graph, 20, 204, 328, 232);
        Put(_home, _down, 20, 448, 160, 24);
        _up.TextAlign = ContentAlignment.TopRight;
        Put(_home, _up, 188, 448, 160, 24);

        // Settings
        var server = Section("Server", 0, 156);
        Put(server, _chain, 112, 8, 102, 28);
        _chain.Font = new Font("Segoe UI", 8.5F);
        _chain.BringToFront(); // the section title is wider than its text
        Put(server, _forget, 222, 8, 130, 28);
        _forget.Font = new Font("Segoe UI", 8.5F);
        Caption(server, "Address", 40);
        Input(server, _host, 130, 40, 222);
        Caption(server, "Port", 76);
        Input(server, _port, 130, 76, 100);
        Caption(server, "User", 112);
        Input(server, _user, 130, 112, 222);

        var login = Section("Login", 164, 192);
        Caption(login, "Method", 40);
        var method = Put(login, new Panel(), 130, 40, 222, 30);
        Put(method, _usePassword, 0, 3, 100, 24);
        Put(method, _useKey, 104, 3, 116, 24);
        Caption(login, "Password", 76);
        _password.UseSystemPasswordChar = _passphrase.UseSystemPasswordChar = true;
        Input(login, _password, 130, 76, 222);
        Caption(login, "Key", 112);
        Put(login, _loadKey, 130, 112, 110, 30);
        Put(login, _keyState, 248, 118, 110, 22);
        Caption(login, "Passphrase", 148);
        Input(login, _passphrase, 130, 148, 222);

        var options = Section("Options", 364, 192);
        Caption(options, "Proxy port", 40);
        Input(options, _localPort, 130, 40, 100);
        Put(options, _ipv6, 246, 42, 106, 26);
        Put(options, _killSwitch, 16, 77, 110, 26);
        Put(options, _buffers, 130, 77, 222, 26);
        Caption(options, "Send / receive", 112);
        Input(options, _sendBuffer, 130, 112, 106);
        Input(options, _receiveBuffer, 246, 112, 106);
        Caption(options, "DNS", 148);
        Put(options, _dns, 130, 148, 108, 30);
        Put(options, _split, 244, 148, 108, 30);
        _dns.Font = _split.Font = new Font("Segoe UI", 8.5F);

        // Log
        var logCard = Put(_pages[2], new CardPanel(), 16, 0, 368, 550);
        Put(logCard, _log, 12, 12, 344, 526);
        _log.HandleCreated += (_, _) => _ = SetWindowTheme(_log.Handle, "DarkMode_Explorer", null);

        var footer = Put(this, Text_("Developed by AliShahmoradi", 8.5F, Theme.Soft), 0, 620, 400, 20);
        footer.TextAlign = ContentAlignment.MiddleCenter;
        ShowPage(0);
    }

    void ShowPage(int index)
    {
        for (var i = 0; i < 3; i++)
        {
            _pages[i].Visible = i == index;
            _tabs[i].BackColor = i == index ? Theme.Button : Theme.Card;
            _tabs[i].Invalidate();
        }
    }

    void SetStatus(string text, Color color)
    {
        _status.Text = text;
        _status.ForeColor = color;
        _name.Text = _profile.Host.Length > 0 ? _profile.Host : "No server yet";
        _flag.SetHost(_profile.Host, color == Theme.Accent ? _profile.LocalPort : null);
        UpdateDetail();
        _home.SetBorder(color == Theme.Accent || color == Theme.Busy ? color : Color.Empty);
    }

    void UpdateDetail() => _detail.Text = _profile.Host.Length == 0 ? "Fill in the Settings tab"
        : (_flag.Country.Length > 0 ? _flag.Country + "  •  " : "") + $"{_profile.User}  •  port {_profile.Port}" + (_profile.Jump.Enabled ? "  •  chain" : "");

    void Tick()
    {
        _time.Text = _uptime.Elapsed.ToString(_uptime.Elapsed.Days > 0 ? @"d\.hh\:mm\:ss" : @"hh\:mm\:ss");
        _ = PollTrafficAsync();
    }

    /// <summary>Upload and download totals as counted by sing-box itself.</summary>
    async Task PollTrafficAsync()
    {
        if (_cts is not { } cts || _polling) return;
        _polling = true;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{SingBoxConfig.ApiPort}/connections");
            request.Headers.Authorization = new("Bearer", SingBoxConfig.ApiSecret);
            using var response = await Api.SendAsync(request, cts.Token);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            var now = (Down: json.RootElement.GetProperty("downloadTotal").GetInt64(),
                       Up: json.RootElement.GetProperty("uploadTotal").GetInt64());
            if (_cts != cts) return;
            if (_last.Down >= 0) Traffic(Math.Max(0, now.Down - _last.Down), Math.Max(0, now.Up - _last.Up));
            _last = now;
        }
        catch (Exception) { } // sing-box is restarting: skip this second
        finally { _polling = false; }
    }

    void Traffic(long down, long up)
    {
        _graph.Add(down, up);
        _down.Text = "↓ " + TrafficGraph.Speed(down);
        _up.Text = "↑ " + TrafficGraph.Speed(up);
    }

    /// <summary>Locks the inputs while connected without graying out their text.</summary>
    void SetEditable(bool editable)
    {
        foreach (var box in new[] { _host, _port, _user, _password, _passphrase, _localPort, _sendBuffer, _receiveBuffer })
            box.ReadOnly = !editable;
        _usePassword.AutoCheck = _useKey.AutoCheck = _buffers.AutoCheck = _killSwitch.AutoCheck = _ipv6.AutoCheck = editable;
        _forget.Enabled = _chain.Enabled = _dns.Enabled = _split.Enabled = editable;
        _loadKey.Enabled = editable && _useKey.Checked;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr window, string? app, string? idList);

    // Dark title bar (Windows 10 2004 and later).
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var dark = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
    }

    void ShowProfile()
    {
        _host.Text = _profile.Host;
        _port.Text = _profile.Port.ToString();
        _user.Text = _profile.User;
        _password.Text = _profile.Password;
        _passphrase.Text = _profile.Passphrase;
        _useKey.Checked = _profile.UseKey;
        _usePassword.Checked = !_profile.UseKey;
        _localPort.Text = _profile.LocalPort.ToString();
        _buffers.Checked = _profile.CustomBuffers;
        _killSwitch.Checked = _profile.KillSwitch;
        _ipv6.Checked = _profile.IPv6;
        ShowDns();
        ShowSplit();
        _sendBuffer.Text = _profile.SendBuffer.ToString();
        _receiveBuffer.Text = _profile.ReceiveBuffer.ToString();
        _keyState.Text = _profile.PrivateKey.Length > 0 ? "Key stored" : "No key";
        UpdateEnabled();
        ShowChain();
        SetStatus("Disconnected", Theme.Text);
    }

    void ShowDns() => _dns.Text = _profile.NetworkDns ? "Network DNS"
        : $"{_profile.Dns}{_profile.Dns2}".Length > 0 ? "Custom DNS" : "Auto (1.1.1.1)";

    void ShowSplit() => _split.Text = _profile.SplitTunnel ? "Split: on" : "Split: off";

    void ShowChain() => _chain.Text = _profile.Jump.Enabled ? "Chain: on" : "Chain: off";

    static int Num(TextBox box, int min, int max, int fallback)
    {
        var value = int.TryParse(box.Text, out var n) ? Math.Clamp(n, min, max) : fallback;
        box.Text = value.ToString();
        return value;
    }

    void ReadProfile()
    {
        _profile.Host = _host.Text.Trim();
        _profile.Port = Num(_port, 1, 65535, 22);
        _profile.User = _user.Text.Trim();
        _profile.UseKey = _useKey.Checked;
        _profile.Password = _password.Text;
        _profile.Passphrase = _passphrase.Text;
        _profile.LocalPort = Num(_localPort, 1024, 65535, 2080);
        _profile.CustomBuffers = _buffers.Checked;
        _profile.KillSwitch = _killSwitch.Checked;
        _profile.IPv6 = _ipv6.Checked;
        _profile.SendBuffer = Num(_sendBuffer, 4096, 4 << 20, 16384);
        _profile.ReceiveBuffer = Num(_receiveBuffer, 4096, 4 << 20, 32768);
    }

    void UpdateEnabled() => _loadKey.Enabled = _useKey.Checked && _cts == null;

    void LoadKey() => Safe(() =>
    {
        using var dialog = new OpenFileDialog { Title = "Private key (OpenSSH or PEM, not .ppk)" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var text = File.ReadAllText(dialog.FileName);
        if (!text.Contains("PRIVATE KEY")) throw new InvalidDataException("Not an OpenSSH/PEM private key.");
        _profile.PrivateKey = text;
        _keyState.Text = "Key loaded";
    });

    async Task ConnectAsync(bool auto)
    {
        ReadProfile();
        if (_profile.Host.Length == 0 || _profile.User.Length == 0 ||
            (_profile.UseKey ? _profile.PrivateKey : _profile.Password).Length == 0)
        {
            Write("Fill in server, user and password or key.");
            ShowPage(1);
            return;
        }

        try { if (!_profile.NetworkDns) DnsServer.ParseList($"{_profile.Dns},{_profile.Dns2}"); }
        catch (FormatException e)
        {
            Write(e.Message);
            ShowPage(2);
            return;
        }

        var cts = _cts = new CancellationTokenSource();
        _connect.Text = "Disconnect";
        _connect.BackColor = Theme.Danger;
        SetEditable(false);
        SetStatus("Connecting...", Theme.Busy);
        var connected = false;
        try
        {
            if (!await TrustHostAsync(cts.Token)) { Disconnect(); return; }
            SettingsStore.Save(_profile);

            var supervisor = _supervisor = new Supervisor(_profile, SingBoxPath);
            supervisor.Log += Write;
            supervisor.State += state => Ui(() =>
            {
                if (_supervisor != supervisor) return;
                if (state == null) { connected = true; _uptime.Restart(); _timer.Start(); }
                else _timer.Stop();
                SetState(state ?? "Connected", state == null);
            });
            await supervisor.RunAsync(auto, cts.Token);
        }
        catch (Exception) when (cts.IsCancellationRequested) { }
        catch (Exception e)
        {
            Write($"Connection failed: {e.Message} {e.InnerException?.Message}");
            // Only the user may lift the block, except when a manual first attempt fails.
            var blocked = KillSwitch.Active && (auto || connected);
            if (blocked) StayBlocked(); else Disconnect();
            _tray.ShowBalloonTip(5000, "SSH Tunnel", blocked
                ? "Tunnel failed; internet stays blocked. Press Disconnect to restore it."
                : "Disconnected: " + e.Message, ToolTipIcon.Error);
        }
    }

    /// <summary>Jump server first: the final server's key can only be read through it.</summary>
    async Task<bool> TrustHostAsync(CancellationToken ct)
    {
        var jump = _profile.Jump;
        var jumpIp = "";
        if (jump.Enabled)
        {
            var owner = $"{jump.Host}:{jump.Port}";
            var trusted = jump.HostKey.Length > 0 && jump.HostKeyOwner == owner;
            if (!trusted || _profile.HostKeyOwner != _profile.KeyOwner())
                jumpIp = (await TunnelSession.ResolveAsync(jump.Host, ct)).ToString();
            if (!trusted)
            {
                Write("Reading jump server host key...");
                var key = await HostKeys.ScanAsync(SingBoxPath, jumpIp, jump.Port, ct);
                if (!Confirm("jump server " + owner, key, ct)) return false;
                (jump.HostKey, jump.HostKeyOwner) = (key, owner);
                SettingsStore.Save(_profile);
            }
            // A scan through a jump server cannot tell whose key was refused, so check the first hop here:
            // otherwise a changed jump key would be offered to the user as the final server's key.
            else if (jumpIp.Length > 0 && await HostKeys.ScanAsync(SingBoxPath, jumpIp, jump.Port, ct) != jump.HostKey)
                throw new InvalidOperationException("Jump server host key mismatch. " +
                    "Use 'Forget host key' in the Chain window only if you know why it changed.");
        }

        if (_profile.HostKey.Length > 0 && _profile.HostKeyOwner == _profile.KeyOwner()) return true;
        Write("Reading server host key...");
        var serverKey = jump.Enabled
            ? await HostKeys.ScanAsync(SingBoxPath, _profile.Host, _profile.Port, ct, jump, jumpIp)
            : await HostKeys.ScanAsync(SingBoxPath,
                (await TunnelSession.ResolveAsync(_profile.Host, ct)).ToString(), _profile.Port, ct);
        if (!Confirm(_profile.KeyOwner(), serverKey, ct)) return false;
        (_profile.HostKey, _profile.HostKeyOwner) = (serverKey, _profile.KeyOwner());
        return true;
    }

    bool Confirm(string owner, string key, CancellationToken ct) => MessageBox.Show(this,
        $"First connection to {owner}\n\n{key.Split(' ')[0]}\n{HostKeys.Fingerprint(key)}\n\n" +
        "Compare this fingerprint with the server's. Trust it?",
        "Verify host key", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
        == DialogResult.Yes && !ct.IsCancellationRequested;

    /// <summary>The tunnel is gone for good but the kill switch stays; the button still says Disconnect.</summary>
    void StayBlocked()
    {
        _supervisor?.Dispose();
        _supervisor = null;
        _timer.Stop();
        Traffic(0, 0);
        SetState("Blocked by kill switch", false);
        Write("Internet is blocked by the kill switch. Press Disconnect to restore it.");
    }

    void Disconnect()
    {
        _cts?.Cancel();
        _cts = null;
        _supervisor?.Dispose();
        _supervisor = null;
        KillSwitch.Disable(); // after sing-box is gone; covers Disconnect and Exit
        _timer.Stop();
        _uptime.Reset();
        _ping.Text = "Ping";
        _time.Text = "00:00:00";
        _last = (-1, -1);
        _graph.Reset();
        _down.Text = "↓ 0 KB/s";
        _up.Text = "↑ 0 KB/s";
        _connect.Text = "Connect";
        SetEditable(true);
        SetState("Disconnected", false);
    }

    void Safe(Action action)
    {
        try { action(); }
        catch (Exception e) { Write("Error: " + e.Message); }
    }

    void Ui(Action action)
    {
        if (IsDisposed) return;
        if (IsHandleCreated && InvokeRequired) BeginInvoke(action); else action();
    }

    void Write(string line) => Ui(() =>
    {
        if (_log.TextLength > 100_000) _log.Text = _log.Text[^50_000..];
        _log.AppendText($"{DateTime.Now:HH:mm:ss}  {line}{Environment.NewLine}");
        if (line.Contains("host key mismatch"))
            _log.AppendText("WARNING: the server key changed. Possible man-in-the-middle. " +
                            "Use 'Forget host key' only if you know why it changed." + Environment.NewLine);
    });
}
