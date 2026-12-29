using System.Runtime.InteropServices;

namespace SshTunnel;

/// <summary>Base of the dialogs: the same cards, rounded inputs and buttons as the main window.</summary>
abstract class ThemedDialog : Form
{
    protected ThemedDialog(string title, int height)
    {
        Text = title;
        Font = new Font("Segoe UI", 9.5F);
        AutoScaleMode = AutoScaleMode.None; // sizes are scaled with Theme.S
        ClientSize = new Size(Theme.S(400), Theme.S(height));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
    }

    /// <summary>OK (accent) and Cancel at the bottom; the caller handles OK.</summary>
    protected RoundButton Buttons(int y)
    {
        var ok = Put(this, Btn("OK", Theme.Accent), 176, y, 100, 34);
        var cancel = Put(this, Btn("Cancel", Theme.Button), 284, y, 100, 34);
        (AcceptButton, CancelButton) = (ok, cancel);
        cancel.DialogResult = DialogResult.Cancel;
        return ok;
    }

    protected CardPanel Card(int y, int height) => Put(this, new CardPanel(), 16, y, 368, height);

    protected static void Title(Control card, string text) =>
        Put(card, new Label { Text = text, ForeColor = Theme.Accent, Font = new Font("Segoe UI", 11F) }, 16, 10, 200, 24);

    protected static void Caption(Control card, string text, int y) =>
        Put(card, new Label { Text = text, ForeColor = Theme.Soft }, 16, y + 6, 108, 22);

    protected static TextBox Box(string value) =>
        new() { Text = value, BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text };

    protected static RoundButton Btn(string text, Color back) => new() { Text = text, BackColor = back };

    protected static void Input(Control card, TextBox box, int x, int y, int width)
    {
        var frame = Put(card, new CardPanel(8, Theme.Input), x, y, width, 30);
        box.SetBounds(Theme.S(10), (frame.Height - box.PreferredHeight) / 2, frame.Width - Theme.S(20), box.PreferredHeight);
        frame.Controls.Add(box);
    }

    protected static T Put<T>(Control parent, T control, int x, int y, int width, int height) where T : Control
    {
        control.SetBounds(Theme.S(x), Theme.S(y), Theme.S(width), Theme.S(height));
        parent.Controls.Add(control);
        return control;
    }

    // Dark title bar (Windows 10 2004 and later).
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var dark = 1;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
    }
}
