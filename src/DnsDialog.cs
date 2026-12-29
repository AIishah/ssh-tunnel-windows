namespace SshTunnel;

/// <summary>Primary and backup DNS server, or the DNS of the local network.</summary>
sealed class DnsDialog : ThemedDialog
{
    public DnsDialog(Profile profile) : base("DNS", 366)
    {
        var mode = Card(12, 92);
        var network = Put(mode, new CheckBox { Text = "Use my network's DNS", Checked = profile.NetworkDns }, 16, 10, 336, 26);
        Put(mode, new Label { Text = "Bypasses the tunnel: your ISP sees the domain names.",
            ForeColor = Theme.Busy }, 34, 40, 322, 42);

        var servers = Card(112, 194);
        Title(servers, "Servers");
        var first = Box(profile.Dns);
        var second = Box(profile.Dns2);
        first.PlaceholderText = "Auto: 1.1.1.1 (DoH)";
        second.PlaceholderText = "Auto: 1.0.0.1 (DoH)";
        Caption(servers, "Primary", 40);
        Input(servers, first, 100, 40, 252);
        Caption(servers, "Backup", 76);
        Input(servers, second, 100, 76, 252);
        Put(servers, new Label { Text = "IP address:  178.22.122.100\nDoH:  https://free.shecan.ir/dns-query\n" +
            "Asked through the tunnel, from the exit server.", ForeColor = Theme.Soft }, 16, 118, 340, 64);

        var ok = Buttons(318);

        // ReadOnly instead of disabled: a disabled TextBox would lose the theme colors.
        void ApplyMode()
        {
            foreach (var box in new[] { first, second })
            {
                box.ReadOnly = network.Checked;
                box.ForeColor = network.Checked ? Color.Gray : Theme.Text;
            }
        }
        network.CheckedChanged += (_, _) => ApplyMode();
        ApplyMode();

        ok.Click += (_, _) =>
        {
            try { if (!network.Checked) DnsServer.ParseList($"{first.Text},{second.Text}"); }
            catch (FormatException e)
            {
                MessageBox.Show(this, e.Message, Text);
                return;
            }
            (profile.NetworkDns, profile.Dns, profile.Dns2) = (network.Checked, first.Text.Trim(), second.Text.Trim());
            DialogResult = DialogResult.OK;
        };
    }
}
