namespace SshTunnel;

/// <summary>Settings of the jump server (first hop). The Settings tab keeps the final server.</summary>
sealed class ChainDialog : ThemedDialog
{
    readonly CheckBox _enabled = new() { Text = "Connect through a jump server" };
    readonly TextBox _host, _port, _user, _password, _passphrase;
    readonly RadioButton _usePassword = new() { Text = "Password" }, _useKey = new() { Text = "Private key" };
    readonly RoundButton _loadKey = Btn("Load key...", Theme.Button), _forget = Btn("Forget host key", Theme.Button);
    readonly Label _keyState = new() { ForeColor = Theme.Soft };
    string _privateKey, _hostKey, _hostKeyOwner;

    public ChainDialog(JumpServer jump) : base("Chain", 436)
    {
        (_privateKey, _hostKey, _hostKeyOwner) = (jump.PrivateKey, jump.HostKey, jump.HostKeyOwner);
        _host = Box(jump.Host);
        _port = Box(jump.Port.ToString());
        _user = Box(jump.User);
        _password = Box(jump.Password);
        _passphrase = Box(jump.Passphrase);
        _password.UseSystemPasswordChar = _passphrase.UseSystemPasswordChar = true;
        _enabled.Checked = jump.Enabled;
        (_useKey.Checked, _usePassword.Checked) = (jump.UseKey, !jump.UseKey);
        _keyState.Text = _privateKey.Length > 0 ? "Key stored" : "No key";
        _forget.Enabled = _hostKey.Length > 0;

        var server = Card(12, 164);
        Put(server, _enabled, 16, 10, 336, 26);
        Caption(server, "Address", 44);
        Input(server, _host, 130, 44, 222);
        Caption(server, "Port", 80);
        Input(server, _port, 130, 80, 100);
        Caption(server, "User", 116);
        Input(server, _user, 130, 116, 222);

        var login = Card(184, 192);
        Title(login, "Login");
        Caption(login, "Method", 40);
        var method = Put(login, new Panel(), 130, 40, 222, 30);
        Put(method, _usePassword, 0, 3, 100, 24);
        Put(method, _useKey, 104, 3, 116, 24);
        Caption(login, "Password", 76);
        Input(login, _password, 130, 76, 222);
        Caption(login, "Key", 112);
        Put(login, _loadKey, 130, 112, 110, 30);
        Put(login, _keyState, 248, 118, 110, 22);
        Caption(login, "Passphrase", 148);
        Input(login, _passphrase, 130, 148, 222);

        Put(this, _forget, 16, 388, 140, 34);
        var ok = Buttons(388);

        _useKey.CheckedChanged += (_, _) => _loadKey.Enabled = _useKey.Checked;
        _loadKey.Enabled = _useKey.Checked;
        _loadKey.Click += (_, _) => LoadKey();
        _forget.Click += (_, _) => { _hostKey = _hostKeyOwner = ""; _forget.Enabled = false; };
        ok.Click += (_, _) =>
        {
            if (_enabled.Checked && (_host.Text.Trim().Length == 0 || _user.Text.Trim().Length == 0 ||
                (_useKey.Checked ? _privateKey : _password.Text).Length == 0))
            {
                MessageBox.Show(this, "Fill in address, user and password or key.", Text);
                return;
            }
            jump.Enabled = _enabled.Checked;
            jump.Host = _host.Text.Trim();
            jump.Port = int.TryParse(_port.Text, out var port) ? Math.Clamp(port, 1, 65535) : 22;
            jump.User = _user.Text.Trim();
            jump.UseKey = _useKey.Checked;
            jump.Password = _password.Text;
            jump.PrivateKey = _privateKey;
            jump.Passphrase = _passphrase.Text;
            (jump.HostKey, jump.HostKeyOwner) = (_hostKey, _hostKeyOwner);
            DialogResult = DialogResult.OK;
        };
    }

    void LoadKey()
    {
        try
        {
            using var dialog = new OpenFileDialog { Title = "Private key (OpenSSH or PEM, not .ppk)" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var text = File.ReadAllText(dialog.FileName);
            if (!text.Contains("PRIVATE KEY")) throw new InvalidDataException("Not an OpenSSH/PEM private key.");
            (_privateKey, _keyState.Text) = (text, "Key loaded");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, Text); }
    }
}
