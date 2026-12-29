using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace SshTunnel;

/// <summary>Loading screen in the app's theme; closes itself after a short time.</summary>
sealed class SplashForm : Form
{
    const int Milliseconds = 2500;
    readonly Stopwatch _watch = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Bitmap _logo;
    readonly Font _title = new("Segoe UI Semibold", 18F), _small = new("Segoe UI", 9F);

    public SplashForm()
    {
        using (var stream = typeof(SplashForm).Assembly.GetManifestResourceStream("app.ico")!)
        using (var icon = new Icon(stream, 64, 64))
        {
            _logo = icon.ToBitmap();
        }
        Text = "SSH Tunnel";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(Theme.S(360), Theme.S(230));
        BackColor = Theme.Back;
        DoubleBuffered = true;
        Opacity = 0; // shown only once it is painted, so there is no white flash
        using (var path = Theme.Round(new Rectangle(0, 0, Width, Height), Theme.S(16)))
            Region = new Region(path);

        _timer.Tick += (_, _) =>
        {
            Invalidate();
            if (_watch.ElapsedMilliseconds >= Milliseconds) Close();
        };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Refresh();
        Opacity = 1;
        Activate();
        _watch.Start();
        _timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var card = Theme.Round(new Rectangle(1, 1, Width - 3, Height - 3), Theme.S(16)))
        using (var fill = new SolidBrush(Theme.Card))
        using (var border = new Pen(Theme.Accent, Math.Max(1, Theme.S(1))))
        {
            g.FillPath(fill, card);
            g.DrawPath(border, card);
        }

        var logo = Theme.S(64);
        g.DrawImage(_logo, (Width - logo) / 2, Theme.S(30), logo, logo);
        Center(g, "SSH Tunnel", _title, Theme.Text, 108, 36);
        Center(g, "Loading...", _small, Theme.Soft, 146, 22);
        Center(g, "Developed by AliShahmoradi", _small, Theme.Soft, 198, 20);

        var progress = Math.Min(1f, _watch.ElapsedMilliseconds / (float)Milliseconds);
        var bar = new Rectangle(Theme.S(60), Theme.S(178), Width - Theme.S(120), Theme.S(6));
        Bar(g, bar, Theme.Input);
        bar.Width = Math.Max(bar.Height, (int)(bar.Width * progress));
        Bar(g, bar, Theme.Accent);
    }

    void Center(Graphics g, string text, Font font, Color color, int y, int height) =>
        TextRenderer.DrawText(g, text, font, new Rectangle(0, Theme.S(y), Width, Theme.S(height)), color, Theme.Card,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

    static void Bar(Graphics g, Rectangle area, Color color)
    {
        using var path = Theme.Round(area, area.Height / 2);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _logo.Dispose();
            _title.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
