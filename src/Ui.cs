using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Drawing.Drawing2D;

namespace SshTunnel;

static class Theme
{
    public static readonly Color Back = Color.FromArgb(17, 19, 33), Card = Color.FromArgb(27, 30, 48),
        Input = Color.FromArgb(43, 47, 70), Button = Color.FromArgb(68, 75, 106), Text = Color.White,
        Soft = Color.FromArgb(214, 219, 235), Accent = Color.FromArgb(24, 190, 140),
        Busy = Color.FromArgb(245, 170, 40), Danger = Color.FromArgb(214, 74, 90), Up = Color.FromArgb(255, 204, 0);

    static readonly float Dpi = SystemDpi();
    public static int S(int pixels) => (int)Math.Round(pixels * Dpi / 96f);

    static float SystemDpi()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiX;
    }

    public static GraphicsPath Round(Rectangle r, int radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>Rounded panel with an optional colored border.</summary>
class CardPanel : Panel
{
    Color _border = Color.Empty;
    readonly int _radius;
    readonly bool _glow;

    public CardPanel(int radius = 14, Color? back = null, bool glow = false)
    {
        _glow = glow;
        _radius = Theme.S(radius);
        BackColor = back ?? Theme.Card;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    public void SetBorder(Color color) { _border = color; Invalidate(); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Round(new Rectangle(1, 1, Width - 3, Height - 3), _radius);
        using var fill = new SolidBrush(BackColor);
        g.FillPath(fill, path);
        if (_border.IsEmpty) return;
        if (_glow) TopShade(g, path);
        using var pen = new Pen(_border, Math.Max(1, Theme.S(1)));
        g.DrawPath(pen, path);
    }

    /// <summary>Soft light falling from the top edge; it fades out above the buttons.</summary>
    void TopShade(Graphics g, GraphicsPath card)
    {
        using var oval = new GraphicsPath();
        oval.AddEllipse(-Width / 5, -Theme.S(86), Width * 7 / 5, Theme.S(172));
        using var shade = new PathGradientBrush(oval)
        {
            CenterColor = Color.FromArgb(60, _border),
            SurroundColors = new[] { Color.FromArgb(0, _border) },
        };
        var state = g.Save();
        g.SetClip(card);
        g.FillPath(shade, oval);
        g.Restore(state);
    }
}

sealed class RoundButton : Button
{
    bool _hover;

    public RoundButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI Semibold", 10F);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var color = !Enabled ? Theme.Input : _hover ? ControlPaint.Light(BackColor, 0.25f) : BackColor;
        using var path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(10));
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Color.White : Theme.Soft,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Download and upload speed over the last minute.</summary>
sealed class TrafficGraph : Control
{
    readonly List<(long Down, long Up)> _samples = new();

    public TrafficGraph() { DoubleBuffered = true; }

    public void Add(long down, long up)
    {
        _samples.Add((down, up));
        if (_samples.Count > 60) _samples.RemoveAt(0);
        Invalidate();
    }

    public void Reset() { _samples.Clear(); Invalidate(); }

    public static string Speed(long bytes) =>
        bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.0} MB/s" : $"{bytes / 1024.0:0} KB/s";

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var grid = new Pen(Theme.Button) { DashStyle = DashStyle.Dash };
        for (var i = 0; i < 4; i++) g.DrawLine(grid, 0, i * (Height - 2) / 3, Width, i * (Height - 2) / 3);
        var max = 1024L;
        foreach (var s in _samples) max = Math.Max(max, Math.Max(s.Down, s.Up));
        TextRenderer.DrawText(g, Speed(max), Font, new Point(0, Theme.S(4)), Theme.Soft);
        if (_samples.Count < 2) return;
        Line(g, Theme.Accent, max, s => s.Down, 2.5f);
        Line(g, Theme.Up, max, s => s.Up, 1.5f); // thinner, so both show where they meet
    }

    void Line(Graphics g, Color color, long max, Func<(long Down, long Up), long> value, float width)
    {
        var points = _samples.Select((s, i) => new PointF(
            Width - (_samples.Count - 1 - i) * Width / 59f,
            Height - 2 - value(s) * (Height - Theme.S(24)) / (float)max)).ToArray();
        using var pen = new Pen(color, width * Theme.S(96) / 96f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, points);
    }
}

/// <summary>Flag of the country the server's IP belongs to; shows the app icon until it is known.</summary>
sealed class FlagView : Control
{
    string _host = "";
    Image? _flag;
    bool _busy;

    readonly Image _fallback;
    public string Country { get; private set; } = "";
    public event Action? Loaded;

    public FlagView(Image fallback)
    {
        _fallback = fallback;
        DoubleBuffered = true;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    /// <summary>
    /// Shows the country of the exit server. The lookup runs only while connected (proxyPort set) and goes
    /// through the tunnel, so no third party sees the user's own address next to the server's.
    /// </summary>
    public async void SetHost(string host, int? proxyPort)
    {
        if (host != _host) { _host = host; _flag = null; Country = ""; Invalidate(); }
        if (proxyPort is null || host.Length == 0 || _flag != null || _busy) return;
        _busy = true;
        try
        {
            using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"http://127.0.0.1:{proxyPort}") };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
            using var json = JsonDocument.Parse(
                await http.GetStringAsync("http://ip-api.com/json/?fields=status,countryCode")); // free tier: HTTP only
            var code = json.RootElement.GetProperty("countryCode").GetString()!; // missing when the lookup fails
            if (code.Length != 2) return;
            var bytes = await http.GetByteArrayAsync($"https://flagcdn.com/w160/{code.ToLowerInvariant()}.png");
            using var stream = new MemoryStream(bytes);
            using var image = Image.FromStream(stream);
            if (host != _host) return;
            _flag = new Bitmap(image);
            try { Country = new RegionInfo(code).EnglishName; }
            catch (ArgumentException) { Country = code; }
            Invalidate();
            Loaded?.Invoke();
        }
        catch (Exception) { } // cosmetic only: keep the app icon
        finally
        {
            _busy = false;
            if (host != _host) SetHost(_host);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (_flag == null)
        {
            g.DrawImage(_fallback, 0, 0, Height, Height);
            return;
        }
        // Circle: fill with the middle square of the flag.
        var size = Math.Min(Width, Height) - 2;
        var area = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
        var width = Math.Max(size, _flag.Width * size / _flag.Height);
        using var scaled = new Bitmap(size, size);
        using (var sg = Graphics.FromImage(scaled))
        {
            sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            sg.DrawImage(_flag, (size - width) / 2, 0, width, size);
        }
        using var brush = new TextureBrush(scaled, WrapMode.TileFlipXY);
        brush.TranslateTransform(area.X, area.Y);
        g.FillEllipse(brush, area);
        using var pen = new Pen(Color.FromArgb(90, Color.White), Theme.S(1));
        g.DrawEllipse(pen, area);
    }
}
