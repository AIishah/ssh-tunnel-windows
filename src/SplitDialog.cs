namespace SshTunnel;

/// <summary>What skips the tunnel.</summary>
sealed class SplitDialog : ThemedDialog
{
    public SplitDialog(Profile profile) : base("Split tunneling", 422)
    {
        var mode = Card(12, 92);
        var on = Put(mode, new CheckBox { Text = "Enable split tunneling", Checked = profile.SplitTunnel }, 16, 10, 336, 26);
        var iran = Put(mode, new CheckBox { Text = "Iranian sites and IPs go direct", Checked = profile.BypassIran },
            16, 40, 336, 26);

        var custom = Card(112, 250);
        Title(custom, "Also go direct");
        var list = Box(profile.BypassList.ReplaceLineEndings(Environment.NewLine));
        list.Multiline = list.AcceptsReturn = true;
        list.ScrollBars = ScrollBars.Vertical;
        Put(custom, list, 16, 42, 336, 140);
        Put(custom, new Label { Text = "One per line: example.com, 1.2.3.4, 5.6.0.0/16\n" +
            "Direct traffic shows your real IP and ISP DNS.", ForeColor = Theme.Soft }, 16, 192, 340, 44);

        var ok = Buttons(374);
        AcceptButton = null; // Enter adds a line

        ok.Click += (_, _) =>
        {
            try { SplitRules.Parse(list.Text); }
            catch (FormatException e)
            {
                MessageBox.Show(this, e.Message, Text);
                return;
            }
            (profile.SplitTunnel, profile.BypassIran, profile.BypassList) = (on.Checked, iran.Checked, list.Text.Trim());
            DialogResult = DialogResult.OK;
        };
    }
}
