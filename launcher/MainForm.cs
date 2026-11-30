using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MatportLauncher;

/// <summary>Colours, fonts and drawing helpers shared by the launcher's controls (BRA VIce 3).</summary>
internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(7, 12, 22);
    public static readonly Color Side = Color.FromArgb(10, 17, 30);
    public static readonly Color Card = Color.FromArgb(15, 26, 44);
    public static readonly Color CardHover = Color.FromArgb(24, 44, 70);
    public static readonly Color Line = Color.FromArgb(34, 56, 86);
    public static readonly Color Text = Color.FromArgb(234, 242, 252);
    public static readonly Color Muted = Color.FromArgb(136, 160, 190);
    public static readonly Color Pink = Color.FromArgb(96, 200, 255);
    public static readonly Color Orange = Color.FromArgb(120, 214, 255);
    public static readonly Color Green = Color.FromArgb(70, 214, 140);
    public static readonly Color Red = Color.FromArgb(240, 104, 120);
    public static readonly Color Blue = Color.FromArgb(110, 168, 255);

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);
    public static Font Display(float size) => new("Segoe UI Black", size, FontStyle.Regular);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    /// <summary>A colour made from a name, for covers that have no image.</summary>
    public static Color FromName(string name)
    {
        int h = 17;
        foreach (char c in name) h = unchecked(h * 31 + c);
        Color[] picks = [Color.FromArgb(120, 60, 220), Color.FromArgb(220, 60, 120), Color.FromArgb(40, 140, 220), Color.FromArgb(230, 120, 40), Color.FromArgb(30, 170, 140), Color.FromArgb(200, 70, 200)];
        return picks[(int)((uint)h % picks.Length)];
    }

    /// <summary>Dark title bar and, on Windows 11, the Mica backdrop.</summary>
    public static void DarkTitleBar(IntPtr handle)
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(handle, 20, ref on, sizeof(int));
            int mica = 2;
            DwmSetWindowAttribute(handle, 38, ref mica, sizeof(int));
        }
        catch { /* older Windows: plain title bar */ }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>Which graphics cards this PC has, read from the display adapters' driver keys.</summary>
internal static class Gpu
{
    private static List<string>? _names;

    public static IReadOnlyList<string> Names
    {
        get
        {
            if (_names != null) return _names;
            var found = new List<string>();
            try
            {
                using var display = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                foreach (var sub in display?.GetSubKeyNames() ?? [])
                {
                    if (!sub.All(char.IsDigit)) continue;
                    using var key = display!.OpenSubKey(sub);
                    if (key?.GetValue("DriverDesc") is string name && !string.IsNullOrWhiteSpace(name) && !found.Contains(name)) found.Add(name);
                }
            }
            catch { }
            _names = found;
            return found;
        }
    }

    /// <summary>nvidia, amd, intel or unknown: an NVIDIA card anywhere wins, as in play-foxhound.ps1.</summary>
    public static string Vendor
    {
        get
        {
            var all = string.Join(" | ", Names);
            if (all.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || all.Contains("GeForce", StringComparison.OrdinalIgnoreCase)) return "nvidia";
            if (all.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || all.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return "amd";
            if (all.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "intel";
            return "unknown";
        }
    }

    public static string Main =>
        Names.FirstOrDefault(n => n.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || n.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
        ?? Names.FirstOrDefault() ?? "?";

    public static bool DlssPossible => Vendor is "nvidia" or "unknown";
}

/// <summary>A flat, rounded, owner-drawn button.</summary>
internal sealed class PillButton : Control
{
    private bool _hover, _down;
    public Color Fill { get; set; } = Theme.Card;
    public Color? FillTo { get; set; }
    public Color Ink { get; set; } = Theme.Text;
    public float Radius { get; set; } = 12;
    public string Icon { get; set; } = "";

    public PillButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = Theme.Ui(10f, FontStyle.Bold);
        Size = new Size(150, 44);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(0.5f, _down ? 1.5f : 0.5f, Width - 1.5f, Height - 2f);
        using var path = Theme.Round(r, Radius);
        Color a = Enabled ? Fill : Color.FromArgb(30, 34, 52);
        Color b = Enabled ? (FillTo ?? Fill) : a;
        if (_hover && Enabled) { a = ControlPaint.Light(a, 0.18f); b = ControlPaint.Light(b, 0.18f); }
        using (var brush = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), a, b, LinearGradientMode.Horizontal))
            g.FillPath(brush, path);
        if (FillTo == null)
        {
            using var pen = new Pen(_hover && Enabled ? Theme.Pink : Theme.Line, 1f);
            g.DrawPath(pen, path);
        }
        var label = string.IsNullOrEmpty(Icon) ? Text : Icon + "  " + Text;
        TextRenderer.DrawText(g, label, Font, Rectangle.Round(r), Enabled ? Ink : Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>A switch with a label, drawn in the theme.</summary>
internal sealed class Toggle : Control
{
    private bool _on;
    public event EventHandler? Changed;
    public bool On { get => _on; set { if (_on != value) { _on = value; Invalidate(); } } }

    public Toggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = Theme.Ui(10f);
        Size = new Size(260, 30);
    }

    protected override void OnClick(EventArgs e) { On = !On; Changed?.Invoke(this, EventArgs.Empty); base.OnClick(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var track = new RectangleF(1, (Height - 22) / 2f, 42, 22);
        using (var path = Theme.Round(track, 11))
        using (var brush = new SolidBrush(On ? Theme.Pink : Theme.Line))
            g.FillPath(brush, path);
        float knob = On ? track.Right - 19 : track.X + 3;
        using (var white = new SolidBrush(Color.White)) g.FillEllipse(white, knob, track.Y + 3, 16, 16);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(52, 0, Width - 52, Height), Enabled ? Theme.Text : Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>A game in the library grid: its cover (or a gradient with its initials) and its name.</summary>
internal sealed class GameCard : Control
{
    private bool _hover;
    private Image? _cover;
    public GameEntry Game { get; }
    public bool Picked { get; set; }

    public GameCard(GameEntry game)
    {
        Game = game;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(170, 250);
        Margin = new Padding(0, 0, 18, 18);
        Cursor = Cursors.Hand;
        _cover = LoadCover(game.CoverPath);
    }

    public static Image? LoadCover(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try { using var source = Image.FromFile(path); return new Bitmap(source); }
        catch { return null; }
    }

    protected override void Dispose(bool disposing) { if (disposing) _cover?.Dispose(); base.Dispose(disposing); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float lift = _hover ? 0 : 4;
        var art = new RectangleF(2, 2 + lift, Width - 4, Height - 52);
        using (var path = Theme.Round(art, 14))
        {
            g.SetClip(path);
            if (_cover != null) DrawCover(g, _cover, art);
            else
            {
                var tone = Theme.FromName(Game.Name);
                using var brush = new LinearGradientBrush(art, tone, Theme.Back, 60f);
                g.FillRectangle(brush, art);
                var initials = string.Concat(Game.Name.Split(' ', '_', '-').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));
                using var big = Theme.Display(34f);
                TextRenderer.DrawText(g, initials, big, Rectangle.Round(art), Color.FromArgb(230, 255, 255, 255), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            g.ResetClip();
            if (Game.Favorite)
            {
                using var star = Theme.Ui(13f, FontStyle.Bold);
                TextRenderer.DrawText(g, "★", star, new Point((int)art.Right - 28, (int)art.Y + 8), Theme.Orange);
            }
            if (Game.IsMatport)
            {
                var badge = new RectangleF(art.X + 10, art.Y + 10, 64, 22);
                using var bp = Theme.Round(badge, 11);
                using var bb = new SolidBrush(Color.FromArgb(220, Theme.Pink));
                g.FillPath(bb, bp);
                using var bf = Theme.Ui(7.5f, FontStyle.Bold);
                TextRenderer.DrawText(g, "MATPORT", bf, Rectangle.Round(badge), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            using var edge = new Pen(Picked ? Theme.Pink : _hover ? Color.FromArgb(160, Theme.Pink) : Theme.Line, Picked ? 3f : 1.5f);
            g.DrawPath(edge, path);
        }
        using var nameFont = Theme.Ui(10.5f, FontStyle.Bold);
        TextRenderer.DrawText(g, Game.Name, nameFont, new Rectangle(2, Height - 46, Width - 4, 22), Theme.Text, TextFormatFlags.EndEllipsis);
        using var small = Theme.Ui(8.5f);
        var when = Game.LastPlayedUtc.HasValue ? Game.LastPlayedUtc.Value.ToLocalTime().ToString("dd/MM") : "";
        var sub = Game.LaunchCount > 0 ? $"{Game.LaunchCount}× · {when}" : "—";
        TextRenderer.DrawText(g, sub, small, new Rectangle(2, Height - 24, Width - 4, 20), Theme.Muted, TextFormatFlags.EndEllipsis);
    }

    public static void DrawCover(Graphics g, Image image, RectangleF into)
    {
        // Cover-fit: fill the area, cropping what is left over, centred.
        float scale = Math.Max(into.Width / image.Width, into.Height / image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        g.DrawImage(image, into.X + (into.Width - w) / 2, into.Y + (into.Height - h) / 2, w, h);
    }
}

/// <summary>The selected game, big: its art under a gradient, its name, what it was last played and PLAY.</summary>
/// <summary>A rounded panel with a thin border: the cards of the layout.</summary>
internal class CardPanel : Panel
{
    public float Radius { get; set; } = 16;
    public Color Fill { get; set; } = Theme.Card;
    public Color? FillTo { get; set; }

    public CardPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Back;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, Radius);
        using (var brush = new LinearGradientBrush(new RectangleF(0, 0, Width, Height + 1), Fill, FillTo ?? Fill, 90f)) g.FillPath(brush, path);
        using var pen = new Pen(Theme.Line, 1f);
        g.DrawPath(pen, path);
        base.OnPaint(e);
    }
}

/// <summary>A label drawn over a card (no background of its own).</summary>
internal sealed class Caption : Label
{
    public Caption(float size, FontStyle style = FontStyle.Regular, Color? color = null)
    {
        BackColor = Color.Transparent;
        AutoSize = false;
        Font = Theme.Ui(size, style);
        ForeColor = color ?? Theme.Text;
        UseMnemonic = false;
    }
}

/// <summary>The art of the game picked, with a notice over it, in the right column.</summary>
internal sealed class ArtCard : Control
{
    private Image? _art;
    private GameEntry? _game;
    public string NoticeTitle { get; set; } = "";
    public string Notice { get; set; } = "";
    public bool NoticeShown { get; set; } = true;
    public event EventHandler? NoticeClosed;

    public ArtCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Back;
    }

    public GameEntry? Game
    {
        get => _game;
        set { _game = value; _art?.Dispose(); _art = GameCard.LoadCover(value?.CoverPath); Invalidate(); }
    }

    private RectangleF CloseBox => new(Width - 40, 22, 18, 18);

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (NoticeShown && CloseBox.Contains(e.Location)) { NoticeShown = false; Invalidate(); NoticeClosed?.Invoke(this, EventArgs.Empty); }
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, 16);
        g.SetClip(path);
        var tone = _game == null ? Theme.Pink : Theme.FromName(_game.Name);
        using (var bg = new LinearGradientBrush(r, Color.FromArgb(120, tone), Theme.Card, 60f)) g.FillRectangle(bg, r);
        if (_art != null) GameCard.DrawCover(g, _art, r);
        else
        {
            var initials = _game == null ? "BV" : string.Concat(_game.Name.Split(' ', '_', '-').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));
            using var big = Theme.Display(64f);
            TextRenderer.DrawText(g, initials, big, Rectangle.Round(r), Color.FromArgb(70, 255, 255, 255), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        using (var low = new LinearGradientBrush(r, Color.FromArgb(0, Theme.Back), Color.FromArgb(150, Theme.Back), 90f)) g.FillRectangle(low, r);
        g.ResetClip();
        using (var edge = new Pen(Theme.Line, 1f)) g.DrawPath(edge, path);

        if (!NoticeShown) return;
        // The notice: a dark glass box at the top with a thin progress line.
        var box = new RectangleF(14, 12, Width - 28, 74);
        using (var bp = Theme.Round(box, 10))
        {
            using var glass = new SolidBrush(Color.FromArgb(225, 12, 22, 38));
            g.FillPath(glass, bp);
            using var line = new Pen(Theme.Line);
            g.DrawPath(line, bp);
        }
        using var small = Theme.Ui(9f, FontStyle.Bold);
        using var text = Theme.Ui(8.8f);
        TextRenderer.DrawText(g, "i", small, new Point((int)box.X + 14, (int)box.Y + 12), Theme.Text);
        TextRenderer.DrawText(g, NoticeTitle, small, new Point((int)box.X + 34, (int)box.Y + 10), Theme.Text);
        TextRenderer.DrawText(g, Notice, text, new Rectangle((int)box.X + 34, (int)box.Y + 28, (int)box.Width - 70, 38), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        using (var bar = new SolidBrush(Theme.Muted)) g.FillRectangle(bar, box.X + 12, box.Bottom - 8, box.Width * 0.75f, 2);
        var cb = CloseBox;
        using (var cbp = Theme.Round(cb, 4)) using (var cbb = new SolidBrush(Theme.CardHover)) g.FillPath(cbb, cbp);
        TextRenderer.DrawText(g, "✕", small, Rectangle.Round(cb), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void Dispose(bool disposing) { if (disposing) _art?.Dispose(); base.Dispose(disposing); }
}

/// <summary>A game in the icon rail: its cover or initials in a rounded square.</summary>
internal sealed class RailButton : Control
{
    private bool _hover;
    private readonly Image? _cover;
    public string Initials { get; set; } = "";
    public bool Picked { get; set; }
    public string Badge { get; set; } = "";

    public RailButton(Image? cover = null)
    {
        _cover = cover;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Side;
        Size = new Size(52, 52);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void Dispose(bool disposing) { if (disposing) _cover?.Dispose(); base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using var path = Theme.Round(r, 12);
        using (var fill = new SolidBrush(Picked ? Theme.CardHover : _hover ? Theme.Card : Theme.Side)) g.FillPath(fill, path);
        if (_cover != null)
        {
            var inner = RectangleF.Inflate(r, -6, -6);
            using var ip = Theme.Round(inner, 8);
            g.SetClip(ip);
            GameCard.DrawCover(g, _cover, inner);
            g.ResetClip();
        }
        else
        {
            using var f = Theme.Ui(Initials.Length > 1 ? 12f : 16f, FontStyle.Bold);
            TextRenderer.DrawText(g, Initials, f, Rectangle.Round(r), Picked ? Theme.Text : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        if (Picked || _hover)
        {
            using var pen = new Pen(Picked ? Theme.Pink : Theme.Line, Picked ? 1.6f : 1f);
            g.DrawPath(pen, path);
        }
        if (Badge.Length > 0)
        {
            using var bf = Theme.Ui(6.5f, FontStyle.Bold);
            TextRenderer.DrawText(g, Badge, bf, new Point(Width - 18, Height - 16), Theme.Text);
        }
    }
}

public sealed class MainForm : Form
{
    private const string Version = "v3.0.0";
    private const string ReleasesUrl = "https://github.com/0moonknight/BR_Matport-VI_NVIDIA/releases";
    private readonly LauncherSettings _settings = SettingsStore.Load();
    private GameEntry? _selected;

    // Frame
    private readonly Panel _rail = new();
    private readonly Panel _top = new();
    private readonly Panel _body = new();
    private readonly List<PillButton> _tabs = [];
    private readonly ComboBox _language = new();
    private readonly Caption _brand = new(11f, FontStyle.Bold);
    private readonly PillButton _gear = new();

    // Pages
    private readonly Panel _home = new();
    private readonly Panel _library = new();
    private readonly Panel _tools = new();
    private readonly Panel _help = new();

    // Home: the main card
    private readonly CardPanel _main = new() { FillTo = Theme.Side };
    private readonly Caption _kicker = new(8f, FontStyle.Bold, Theme.Muted);
    private readonly Caption _chip = new(7.5f, FontStyle.Bold);
    private readonly Caption _title = new(26f, FontStyle.Bold);
    private readonly CardPanel _segment = new() { Radius = 10, Fill = Theme.Side };
    private readonly PillButton _seriesX = new();
    private readonly PillButton _seriesS = new();
    private readonly CardPanel _ready = new() { Fill = Theme.CardHover, FillTo = Theme.Card };
    private readonly Caption _readyTitle = new(17f, FontStyle.Bold);
    private readonly Caption _readyText = new(10f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _play = new();
    private readonly PillButton _edit = new();
    private readonly Toggle _modMenu = new();
    private readonly PillButton[] _steps = [new(), new(), new()];
    private readonly Caption _helpLine = new(9.5f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _trouble = new();

    // Home: the right column and the bottom row
    private readonly ArtCard _art = new();
    private readonly PillButton _updates = new();
    private readonly CardPanel _versionCard = new();
    private readonly Caption _versionLabel = new(8.5f, FontStyle.Regular, Theme.Muted);
    private readonly Caption _versionValue = new(11f, FontStyle.Bold);
    private readonly CardPanel _statusRow = new();
    private readonly Caption[] _statusKey = [new(8f, FontStyle.Regular, Theme.Muted), new(8f, FontStyle.Regular, Theme.Muted), new(8f, FontStyle.Regular, Theme.Muted)];
    private readonly Caption[] _statusValue = [new(10f, FontStyle.Bold), new(10f, FontStyle.Bold), new(10f, FontStyle.Bold)];
    private readonly CardPanel _now = new();
    private readonly Caption _nowTitle = new(11.5f, FontStyle.Bold);
    private readonly Caption _nowText = new(9f, FontStyle.Regular, Theme.Muted);

    // Library
    private readonly FlowLayoutPanel _grid = new();
    private readonly TextBox _search = new();
    private readonly PillButton _add = new();
    private readonly PillButton _favorite = new();
    private readonly PillButton _remove = new();
    private readonly Caption _gridTitle = new(16f, FontStyle.Bold);

    // Tools and help
    private readonly Caption _toolsTitle = new(20f, FontStyle.Bold), _toolsNote = new(10f, FontStyle.Regular, Theme.Muted);
    private readonly Caption _helpTitle = new(20f, FontStyle.Bold), _helpNote = new(10.5f, FontStyle.Regular, Theme.Muted);
    private PillButton? _nvidia, _amd, _folder, _logs, _saves;

    private bool English => _settings.Language == "en";
    private string T(string pt, string en) => English ? en : pt;

    public MainForm()
    {
        Text = "BRA VIce";
        MinimumSize = new Size(1180, 740);
        Size = new Size(1320, 800);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(10f);
        DoubleBuffered = true;
        _selected = _settings.Games.OrderByDescending(g => g.LastPlayedUtc).FirstOrDefault();
        BuildFrame();
        BuildHome();
        BuildLibrary();
        BuildTools();
        BuildHelp();
        ApplyLanguage();
        ShowPage(0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    // ---- frame: icon rail, top bar, pages ----------------------------------------------------

    private void BuildFrame()
    {
        _rail.Dock = DockStyle.Left; _rail.Width = 80; _rail.BackColor = Theme.Side;
        _rail.Paint += (_, e) => { using var line = new Pen(Theme.Line); e.Graphics.DrawLine(line, _rail.Width - 1, 0, _rail.Width - 1, _rail.Height); };
        _gear.Icon = "⚙"; _gear.Text = ""; _gear.Size = new Size(52, 52); _gear.Fill = Theme.Side; _gear.Radius = 12;
        _gear.Click += (_, _) => ShowPage(2);
        _rail.Controls.Add(_gear);
        _rail.Resize += (_, _) => _gear.Location = new Point(14, _rail.Height - 70);

        _top.Dock = DockStyle.Top; _top.Height = 76; _top.BackColor = Theme.Back;
        _brand.Text = "BRA VIce"; _brand.SetBounds(28, 26, 110, 26);
        _brand.Font = Theme.Ui(12f, FontStyle.Bold);
        _top.Controls.Add(_brand);
        string[] icons = ["🚀", "▦", "⚙", "?"];
        for (int i = 0; i < icons.Length; i++)
        {
            int page = i;
            var b = new PillButton { Icon = icons[i], Size = new Size(140, 44), Radius = 10, Location = new Point(150 + i * 150, 16) };
            b.Click += (_, _) => ShowPage(page);
            _tabs.Add(b);
            _top.Controls.Add(b);
        }
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.FlatStyle = FlatStyle.Flat;
        _language.BackColor = Theme.Card;
        _language.ForeColor = Theme.Text;
        _language.Font = Theme.Ui(10f, FontStyle.Bold);
        _language.Items.AddRange(["Português (Brasil)", "English"]);
        _language.SelectedIndex = English ? 1 : 0;
        _language.Width = 190;
        _language.SelectedIndexChanged += (_, _) =>
        {
            var wanted = _language.SelectedIndex == 1 ? "en" : "pt-BR";
            if (_settings.Language == wanted) return;
            _settings.Language = wanted; Save(); ApplyLanguage();
        };
        _top.Controls.Add(_language);
        _top.Resize += (_, _) => _language.Location = new Point(_top.Width - _language.Width - 28, 24);

        _body.Dock = DockStyle.Fill; _body.BackColor = Theme.Back; _body.Padding = new Padding(28, 4, 28, 24);
        foreach (var p in new[] { _home, _library, _tools, _help }) { p.Dock = DockStyle.Fill; p.BackColor = Theme.Back; _body.Controls.Add(p); }

        Controls.Add(_body);
        Controls.Add(_top);
        Controls.Add(_rail);
    }

    private void RefreshRail()
    {
        foreach (var old in _rail.Controls.OfType<RailButton>().ToList()) { _rail.Controls.Remove(old); old.Dispose(); }
        int y = 18;
        foreach (var game in _settings.Games.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayedUtc).Take(9))
        {
            var initials = string.Concat(game.Name.Split(' ', '_', '-').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));
            var b = new RailButton(GameCard.LoadCover(game.CoverPath)) { Initials = initials, Picked = ReferenceEquals(game, _selected), Badge = game.IsMatport ? "VI" : "", Location = new Point(14, y) };
            b.Click += (_, _) => { Select(game); ShowPage(0); };
            _rail.Controls.Add(b);
            y += 62;
        }
        var add = new RailButton { Initials = "+", Location = new Point(14, y) };
        add.Click += (_, _) => AddGame();
        _rail.Controls.Add(add);
    }

    private void ShowPage(int page)
    {
        _home.Visible = page == 0;
        _library.Visible = page == 1;
        _tools.Visible = page == 2;
        _help.Visible = page == 3;
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Fill = i == page ? Theme.CardHover : Theme.Back;
            _tabs[i].Ink = i == page ? Theme.Text : Theme.Muted;
            _tabs[i].Invalidate();
        }
        if (page == 1) RefreshGames();
        if (page == 0) RefreshHome();
    }

    // ---- home --------------------------------------------------------------------------------

    private void BuildHome()
    {
        _chip.TextAlign = ContentAlignment.MiddleCenter;
        _seriesX.Text = "Series X"; _seriesS.Text = "Series S";
        foreach (var b in new[] { _seriesX, _seriesS }) { b.Size = new Size(150, 34); b.Radius = 8; b.Font = Theme.Ui(9.5f, FontStyle.Bold); }
        _seriesX.Click += (_, _) => SetConsole("series-x");
        _seriesS.Click += (_, _) => SetConsole("series-s");
        _segment.Controls.AddRange([_seriesX, _seriesS]);
        _seriesX.Location = new Point(5, 5); _seriesS.Location = new Point(159, 5);
        _segment.Size = new Size(314, 44);

        _play.Fill = Theme.Pink; _play.FillTo = Theme.Orange; _play.Ink = Color.FromArgb(8, 20, 36); _play.Radius = 10;
        _play.Font = Theme.Ui(12f, FontStyle.Bold); _play.Size = new Size(240, 50);
        _play.Click += (_, _) => LaunchSelected();
        _edit.Size = new Size(140, 50); _edit.Radius = 10; _edit.Icon = "✎";
        _edit.Click += (_, _) => EditSelected();
        _modMenu.Width = 250;
        _modMenu.Changed += (_, _) => { if (_selected != null) { _selected.ModMenu = _modMenu.On; Save(); RefreshHome(); } };
        foreach (var s in _steps) { s.Size = new Size(140, 46); s.Radius = 10; s.Font = Theme.Ui(9f, FontStyle.Bold); s.Cursor = Cursors.Default; }
        _trouble.Size = new Size(170, 38); _trouble.Radius = 8; _trouble.Font = Theme.Ui(9f, FontStyle.Bold);
        _trouble.Click += (_, _) => OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs"));
        _ready.Controls.AddRange([_readyTitle, _readyText, _play, _edit, _modMenu, _helpLine, _trouble]);
        _ready.Controls.AddRange(_steps);
        _ready.Paint += (_, e) =>
        {
            using var line = new Pen(Theme.Line);
            int y = _helpLine.Top - 12;
            e.Graphics.DrawLine(line, 24, y, _ready.Width - 24, y);
        };
        _main.Controls.AddRange([_kicker, _chip, _title, _segment, _ready]);

        _updates.Icon = "↗"; _updates.Size = new Size(190, 36); _updates.Radius = 8; _updates.Font = Theme.Ui(9f, FontStyle.Bold);
        _updates.Fill = Color.FromArgb(14, 24, 40);
        _updates.Click += (_, _) => OpenUrl(ReleasesUrl);
        _art.Controls.Add(_updates);
        _versionCard.Controls.AddRange([_versionLabel, _versionValue]);
        _statusRow.Controls.AddRange(_statusKey);
        _statusRow.Controls.AddRange(_statusValue);
        _statusRow.Paint += (_, e) =>
        {
            using var line = new Pen(Theme.Line);
            int third = _statusRow.Width / 3;
            e.Graphics.DrawLine(line, third, 18, third, _statusRow.Height - 18);
            e.Graphics.DrawLine(line, 2 * third, 18, 2 * third, _statusRow.Height - 18);
        };
        _now.Controls.AddRange([_nowTitle, _nowText]);

        _home.Controls.AddRange([_main, _art, _versionCard, _statusRow, _now]);
        _home.Resize += (_, _) => LayoutHome();
    }

    private void LayoutHome()
    {
        int w = _home.ClientSize.Width, h = _home.ClientSize.Height;
        if (w < 200 || h < 200) return;
        int gap = 18, right = Math.Max(340, w * 33 / 100), left = w - right - gap;
        int bottomH = 96, topH = h - bottomH - gap;
        _main.SetBounds(0, 0, left, topH);
        _statusRow.SetBounds(0, topH + gap, left, bottomH);
        int versionH = 86;
        _art.SetBounds(left + gap, 0, right, topH - versionH - gap);
        _versionCard.SetBounds(left + gap, topH - versionH, right, versionH);
        _now.SetBounds(left + gap, topH + gap, right, bottomH);

        _kicker.SetBounds(34, 30, left - 200, 18);
        _chip.SetBounds(left - 130, 26, 100, 26);
        _title.SetBounds(30, 54, left - 60, 50);
        _segment.Location = new Point(34, 110);
        int readyTop = 176;
        _ready.SetBounds(34, readyTop, left - 68, Math.Max(250, topH - readyTop - 30));
        int rw = _ready.Width;
        _readyTitle.SetBounds(24, 24, rw - 48, 32);
        _readyText.SetBounds(24, 62, rw - 48, 40);
        _play.Location = new Point(24, 108);
        _edit.Location = new Point(_play.Right + 12, 108);
        _modMenu.Location = new Point(_edit.Right + 18, 118);
        for (int i = 0; i < _steps.Length; i++) _steps[i].Location = new Point(24 + i * 150, 172);
        int helpY = _ready.Height - 54;
        _helpLine.SetBounds(24, helpY + 8, rw - 240, 24);
        _trouble.Location = new Point(rw - _trouble.Width - 24, helpY);

        _updates.Location = new Point(16, _art.Height - 56);
        _versionLabel.SetBounds(24, 20, right - 48, 18);
        _versionValue.SetBounds(24, 42, right - 48, 24);
        int third = left / 3;
        for (int i = 0; i < 3; i++)
        {
            _statusKey[i].SetBounds(i * third + 26, 24, third - 40, 18);
            _statusValue[i].SetBounds(i * third + 26, 50, third - 40, 22);
        }
        _nowTitle.SetBounds(26, 22, right - 52, 24);
        _nowText.SetBounds(26, 50, right - 52, 36);
        _main.Invalidate(); _ready.Invalidate(); _statusRow.Invalidate();
    }

    private string RepoRuntime => Path.Combine(FindRepositoryRoot() ?? "", "target", "release", "victory.exe");
    private static string PreloadMarker => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "cache-nv9", "matport-preload-ok.txt");

    private void RefreshHome()
    {
        var game = _selected;
        bool has = game != null, matport = game?.IsMatport == true;
        bool root = FindRepositoryRoot() != null;
        bool runtime = root && File.Exists(RepoRuntime);
        bool shaders = File.Exists(PreloadMarker);
        _art.Game = game;
        _kicker.Text = matport ? T("◆  BIBLIOTECA DE JOGOS  ·  MATPORT VI", "◆  GAME LIBRARY  ·  MATPORT VI") : T("◆  BIBLIOTECA DE JOGOS", "◆  GAME LIBRARY");
        _chip.Text = "● " + Gpu.Vendor.ToUpperInvariant();
        _chip.ForeColor = Gpu.Vendor == "nvidia" ? Theme.Green : Gpu.Vendor == "amd" ? Theme.Red : Theme.Muted;
        _title.Text = game?.Name ?? "BRA VIce";
        _segment.Visible = matport;
        if (matport)
        {
            bool s = game!.ConsoleProfile == "series-s";
            _seriesX.Fill = s ? Theme.Side : Theme.CardHover; _seriesX.Ink = s ? Theme.Muted : Theme.Text;
            _seriesS.Fill = s ? Theme.CardHover : Theme.Side; _seriesS.Ink = s ? Theme.Text : Theme.Muted;
            _seriesX.Invalidate(); _seriesS.Invalidate();
        }
        _play.Visible = _edit.Visible = has;
        _modMenu.Visible = matport;
        foreach (var st in _steps) st.Visible = matport;
        if (!has)
        {
            _readyTitle.Text = T("Adicione um jogo", "Add a game");
            _readyText.Text = T("Clique em + na barra à esquerda e escolha o executável. Para o GTA VI, o game_scarlett_master.exe.",
                                "Click + in the bar on the left and pick the executable. For GTA VI, game_scarlett_master.exe.");
        }
        else if (matport)
        {
            _modMenu.On = game!.ModMenu;
            string dlss = Gpu.DlssPossible ? (game.DlssMode == "off" ? "DLSS off" : "DLSS " + game.DlssMode) : T("upscaler do jogo", "game's upscaler");
            string fg = Gpu.DlssPossible && game.FrameGeneration ? $"FG {game.FrameGenerationMultiplier}x" : "FG off";
            _readyTitle.Text = T("Pronto para jogar", "Ready to play");
            _readyText.Text = T($"{dlss}  ·  {fg}. Um clique em JOGAR: a preparação acontece antes do jogo abrir.",
                                $"{dlss}  ·  {fg}. One click on PLAY: everything is prepared before the game opens.");
            SetStep(0, T("Preparar", "Prepare"), runtime);
            SetStep(1, "Shaders", shaders);
            SetStep(2, T("Jogar", "Play"), false);
        }
        else
        {
            _readyTitle.Text = T("Pronto para jogar", "Ready to play");
            _readyText.Text = T("Jogo de PC: abre direto, com os argumentos e a pasta que você salvou.", "PC game: starts directly with the arguments and folder you saved.");
        }
        _helpLine.Text = T("Precisa de ajuda com este status?", "Need help with this status?");
        _art.NoticeTitle = game?.Name ?? "BRA VIce";
        _art.Notice = matport
            ? T("No jogo: F1 opções, F3 FPS, F11 mod menu. Faça backup dos saves antes de usar cheats.", "In game: F1 options, F3 FPS, F11 mod menu. Back up your saves before using cheats.")
            : T("Sua biblioteca fica no seu PC. Nenhum arquivo de jogo vem com o lançador.", "Your library stays on your PC. No game files ship with the launcher.");

        _statusValue[0].Text = Gpu.Main.Length > 26 ? Gpu.Main[..26] + "…" : Gpu.Main;
        _statusValue[1].Text = !root ? T("PASTA?", "FOLDER?") : runtime ? T("PRONTO", "READY") : T("BAIXA AO JOGAR", "ON FIRST PLAY");
        _statusValue[2].Text = shaders ? T("PREPARADOS", "PREPARED") : T("NO 1º JOGO", "ON FIRST PLAY");
        _statusValue[1].ForeColor = runtime ? Theme.Green : Theme.Text;
        _statusValue[2].ForeColor = shaders ? Theme.Green : Theme.Text;
        _nowTitle.Text = T("Status atual", "Current status");
        _nowText.Text = !root
            ? T("Escolha a pasta do Matport em Ferramentas.", "Pick the Matport folder in Tools.")
            : !runtime ? T("O runtime é baixado e conferido no primeiro JOGAR.", "The runtime is downloaded and verified on the first PLAY.")
            : !shaders ? T("Os shaders são preparados uma vez, antes do primeiro jogo.", "Shaders are prepared once, before the first game.")
            : T("Tudo pronto. Clique em JOGAR.", "All set. Click PLAY.");
        LayoutHome();
        RefreshRail();
        _home.Invalidate(true);
    }

    private void SetStep(int i, string label, bool done)
    {
        _steps[i].Text = $"{(done ? "✓" : (i + 1).ToString())}   {label}";
        _steps[i].Fill = done ? Color.FromArgb(20, 44, 66) : Theme.Card;
        _steps[i].Ink = done ? Theme.Pink : Theme.Text;
        _steps[i].Invalidate();
    }

    private void SetConsole(string profile)
    {
        if (_selected == null) return;
        _selected.ConsoleProfile = profile;
        Save(); RefreshHome();
    }

    // ---- library -----------------------------------------------------------------------------

    private void BuildLibrary()
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Theme.Back };
        _gridTitle.SetBounds(0, 10, 360, 34);
        _search.SetBounds(0, 16, 240, 30);
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.BackColor = Theme.Card;
        _search.ForeColor = Theme.Text;
        _search.TextChanged += (_, _) => RefreshGames();
        _add.Icon = "+"; _add.Size = new Size(170, 40); _add.Radius = 10;
        _add.Click += (_, _) => AddGame();
        _favorite.Size = new Size(140, 40); _favorite.Radius = 10;
        _favorite.Click += (_, _) => ToggleFavorite();
        _remove.Icon = "✕"; _remove.Size = new Size(130, 40); _remove.Radius = 10; _remove.Ink = Theme.Red;
        _remove.Click += (_, _) => RemoveSelected();
        bar.Controls.AddRange([_gridTitle, _search, _add, _favorite, _remove]);
        bar.Resize += (_, _) =>
        {
            _add.Location = new Point(bar.Width - _add.Width, 8);
            _remove.Location = new Point(_add.Left - _remove.Width - 10, 8);
            _favorite.Location = new Point(_remove.Left - _favorite.Width - 10, 8);
            _search.Location = new Point(_favorite.Left - _search.Width - 16, 14);
        };
        _grid.Dock = DockStyle.Fill;
        _grid.AutoScroll = true;
        _grid.BackColor = Theme.Back;
        _grid.Padding = new Padding(0, 8, 0, 0);
        _library.Controls.Add(_grid);
        _library.Controls.Add(bar);
    }

    private void RefreshGames()
    {
        var filter = _search.Text.Trim();
        _grid.SuspendLayout();
        var old = _grid.Controls.Cast<Control>().ToList();
        _grid.Controls.Clear();
        foreach (var c in old) c.Dispose();
        var games = _settings.Games
            .Where(g => filter.Length == 0 || g.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayedUtc);
        foreach (var game in games)
        {
            var card = new GameCard(game) { Picked = ReferenceEquals(game, _selected) };
            card.Click += (_, _) => Select(game);
            card.DoubleClick += (_, _) => { Select(game); ShowPage(0); };
            _grid.Controls.Add(card);
        }
        _grid.ResumeLayout();
        UpdateLibraryButtons();
    }

    private void UpdateLibraryButtons()
    {
        bool has = _selected != null;
        _favorite.Enabled = _remove.Enabled = has;
        _favorite.Icon = _selected?.Favorite == true ? "★" : "☆";
        _favorite.Text = _selected?.Favorite == true ? T("Favorito", "Favourite") : T("Favoritar", "Favourite");
    }

    private void Select(GameEntry game)
    {
        _selected = game;
        foreach (var c in _grid.Controls.OfType<GameCard>()) { c.Picked = ReferenceEquals(c.Game, game); c.Invalidate(); }
        UpdateLibraryButtons();
        RefreshHome();
    }

    // ---- tools and help ----------------------------------------------------------------------

    private PillButton ToolButton(Panel into, string icon, int row, int col, EventHandler click)
    {
        var b = new PillButton { Icon = icon, Size = new Size(300, 56), Left = col * 318, Top = 70 + row * 72, Radius = 12 };
        b.Click += click;
        into.Controls.Add(b);
        return b;
    }

    private void BuildTools()
    {
        _toolsTitle.SetBounds(0, 8, 800, 44);
        _tools.Controls.Add(_toolsTitle);
        _nvidia = ToolButton(_tools, "⬇", 0, 0, (_, _) => RunDependencyScript("Get-NVIDIA-DLSS.cmd"));
        _amd = ToolButton(_tools, "⬇", 0, 1, (_, _) => RunDependencyScript("Get-AMD-FSR.cmd"));
        _folder = ToolButton(_tools, "📁", 1, 0, (_, _) => ChooseMatportRepository());
        _logs = ToolButton(_tools, "🗎", 1, 1, (_, _) => OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs")));
        _saves = ToolButton(_tools, "💾", 2, 0, (_, _) => OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data", "7952987A", "saves")));
        _toolsNote.SetBounds(0, 300, 900, 170);
        _tools.Controls.Add(_toolsNote);
    }

    private void BuildHelp()
    {
        _helpTitle.SetBounds(0, 8, 800, 44);
        _helpNote.SetBounds(0, 66, 900, 360);
        _help.Controls.AddRange([_helpTitle, _helpNote]);
    }

    private void ApplyLanguage()
    {
        _tabs[0].Text = T("Iniciar", "Home");
        _tabs[1].Text = T("Biblioteca", "Library");
        _tabs[2].Text = T("Ferramentas", "Tools");
        _tabs[3].Text = T("Ajuda", "Help");
        _play.Text = T("JOGAR", "PLAY");
        _edit.Text = T("Ajustes", "Settings");
        _modMenu.Text = T("Mod menu F11 (cheats)", "F11 mod menu (cheats)");
        _trouble.Text = T("Solução de problemas", "Troubleshooting");
        _updates.Text = T("Buscar atualizações", "Check for updates");
        _versionLabel.Text = T("Versão do launcher", "Launcher version");
        _versionValue.Text = Version;
        _statusKey[0].Text = T("Placa de vídeo", "Graphics card");
        _statusKey[1].Text = "Runtime";
        _statusKey[2].Text = "Shaders";
        _add.Text = T("Adicionar jogo", "Add game");
        _remove.Text = T("Remover", "Remove");
        _gridTitle.Text = T("Sua biblioteca", "Your library");
        _toolsTitle.Text = T("Ferramentas", "Tools");
        _nvidia!.Text = T("Baixar NVIDIA DLSS", "Get NVIDIA DLSS");
        _amd!.Text = T("Baixar AMD FSR", "Get AMD FSR");
        _folder!.Text = T("Pasta do Matport", "Matport folder");
        _logs!.Text = T("Abrir logs", "Open logs");
        _saves!.Text = T("Abrir saves", "Open saves");
        _toolsNote.Text = T(
            $"Placa detectada: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}).\n\n" +
            "NVIDIA: DLSS e geração de quadros funcionam (RTX 20 em diante; 3x/4x só RTX 50).\n" +
            "AMD/Intel: DLSS e a geração de quadros desta camada ficam desligados; o jogo usa o upscaler dele. Com 16 GB de RAM use Series S.\n\n" +
            "Os arquivos da NVIDIA e da AMD vêm dos repositórios oficiais e são conferidos antes do uso.",
            $"Detected card: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}).\n\n" +
            "NVIDIA: DLSS and frame generation work (RTX 20 and later; 3x/4x on RTX 50 only).\n" +
            "AMD/Intel: DLSS and this layer's frame generation stay off; the game uses its own upscaler. With 16 GB of RAM use Series S.\n\n" +
            "NVIDIA and AMD files come from the official repositories and are verified before use.");
        _helpTitle.Text = T("Ajuda", "Help");
        _helpNote.Text = T(
            "BRA VIce: biblioteca de jogos com o Matport VI integrado.\n\n" +
            "• Iniciar: o jogo escolhido, o perfil (Series X ou S) e JOGAR. Um clique basta: o runtime e os shaders são preparados antes do jogo abrir, e só na primeira vez.\n" +
            "• Barra da esquerda: seus jogos; + adiciona um jogo.\n" +
            "• Ajustes: DLSS, geração de quadros, capa e mod menu.\n" +
            "• No jogo: F1 abre as opções, F3 mostra o FPS e F11 abre o mod menu (só se estiver ligado).\n\n" +
            "Problemas? Solução de problemas abre a pasta de logs; mande o log mais novo.",
            "BRA VIce: game library with Matport VI built in.\n\n" +
            "• Home: the game picked, its profile (Series X or S) and PLAY. One click is enough: the runtime and shaders are prepared before the game opens, only the first time.\n" +
            "• Left bar: your games; + adds one.\n" +
            "• Settings: DLSS, frame generation, cover and mod menu.\n" +
            "• In game: F1 opens the options, F3 shows FPS, F11 opens the mod menu (only when enabled).\n\n" +
            "Problems? Troubleshooting opens the logs folder; send the newest log.");
        if (_language.SelectedIndex != (English ? 1 : 0)) _language.SelectedIndex = English ? 1 : 0;
        UpdateLibraryButtons();
        RefreshHome();
    }

    // ---- actions -----------------------------------------------------------------------------

    private void AddGame()
    {
        using var dialog = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", Title = T("Selecione o executável do jogo", "Select a game executable"), CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = Path.GetFullPath(dialog.FileName);
        if (_settings.Games.Any(g => string.Equals(g.ExecutablePath, path, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, T("Este jogo já está na biblioteca.", "This game is already in your library."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var name = Path.GetFileNameWithoutExtension(path);
        bool matport = name.Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
        var game = new GameEntry
        {
            Name = matport ? "GTA VI" : name,
            ExecutablePath = path,
            WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory,
            IsMatport = matport,
        };
        if (matport)
        {
            // What ran best: Series S 720p, DLSS performance and frame generation 2x on NVIDIA;
            // Series S with the game's own upscaler on AMD.
            game.ConsoleProfile = "series-s";
            game.DlssMode = Gpu.DlssPossible ? "performance" : "off";
            game.FrameGeneration = Gpu.DlssPossible;
        }
        _settings.Games.Add(game);
        _selected = game;
        Save(); RefreshGames(); ShowPage(0);
    }

    private void EditSelected()
    {
        var game = _selected;
        if (game == null) return;
        using var dialog = new GameEditForm(game, English);
        if (dialog.ShowDialog(this) == DialogResult.OK) { Save(); RefreshGames(); RefreshHome(); }
    }

    private void RemoveSelected()
    {
        var game = _selected;
        if (game == null) return;
        var answer = MessageBox.Show(this, T($"Remover {game.Name} da biblioteca? Os arquivos do jogo não serão apagados.", $"Remove {game.Name} from your library? Game files will not be deleted."), "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        _settings.Games.Remove(game);
        _selected = _settings.Games.FirstOrDefault();
        Save(); RefreshGames(); RefreshHome();
    }

    private void ToggleFavorite()
    {
        if (_selected == null) return;
        _selected.Favorite = !_selected.Favorite;
        Save(); RefreshGames(); RefreshHome();
    }

    private void LaunchSelected()
    {
        var game = _selected;
        if (game == null) return;
        if (!File.Exists(game.ExecutablePath))
        {
            MessageBox.Show(this, T("Executável não encontrado. Abra Ajustes e escolha o arquivo certo.", "Executable not found. Open Settings and pick the right file."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            if (game.IsMatport) LaunchMatport(game);
            else Process.Start(new ProcessStartInfo { FileName = game.ExecutablePath, Arguments = game.Arguments, WorkingDirectory = Directory.Exists(game.WorkingDirectory) ? game.WorkingDirectory : Path.GetDirectoryName(game.ExecutablePath)!, UseShellExecute = true });
            game.LastPlayedUtc = DateTime.UtcNow; game.LaunchCount++;
            Save(); RefreshHome();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, T("Não foi possível iniciar o jogo", "Could not start game"), MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void LaunchMatport(GameEntry game)
    {
        var root = FindRepositoryRoot() ?? throw new DirectoryNotFoundException(T(
            "Scripts do Matport não encontrados. Em Ferramentas, escolha a Pasta do Matport.",
            "Matport scripts were not found. In Tools, pick the Matport folder."));
        var script = Path.Combine(root, "scripts", "play-foxhound.ps1");
        if (!File.Exists(script)) throw new FileNotFoundException("scripts/play-foxhound.ps1", script);
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, WorkingDirectory = root };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(script);
        psi.ArgumentList.Add("-Exe"); psi.ArgumentList.Add(game.ExecutablePath);
        psi.ArgumentList.Add("-Build"); psi.ArgumentList.Add("release");
        // Console profile and frame generation are independent, as in the upstream script.
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        // DLSS and this layer's frame generation run on NVIDIA only (the script checks again).
        bool nvidia = Gpu.DlssPossible;
        psi.ArgumentList.Add("-Dlss");
        psi.ArgumentList.Add(!nvidia ? "off" : game.DlssMode is "off" or "quality" or "balanced" or "performance" or "dlaa" ? game.DlssMode : "quality");
        psi.ArgumentList.Add("-FgType");
        psi.ArgumentList.Add(game.FrameGenerationType is "auto" or "dlss" or "fsr" ? game.FrameGenerationType : "auto");
        psi.ArgumentList.Add(nvidia && game.FrameGeneration ? "-FrameGen" : "-NoFrameGen");
        psi.ArgumentList.Add("-FrameGenX");
        var frameMultiplier = game.FrameGenerationType == "fsr" ? 2 : Math.Clamp(game.FrameGenerationMultiplier, 2, 6);
        psi.ArgumentList.Add(frameMultiplier.ToString());
        if (game.ModMenu) psi.ArgumentList.Add("-Cheats");
        Process.Start(psi);
    }

    private string? FindRepositoryRoot()
    {
        var candidates = new[] { _settings.MatportRepositoryPath, AppContext.BaseDirectory, Environment.CurrentDirectory };
        foreach (var start in candidates.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; dir != null && i < 6; i++, dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "scripts", "play-foxhound.ps1"))) return dir.FullName;
        }
        return null;
    }

    private void ChooseMatportRepository()
    {
        using var dialog = new FolderBrowserDialog { Description = T("Selecione a pasta do Matport VI (a que contém scripts)", "Select the Matport VI folder (containing scripts)") };
        if (Directory.Exists(_settings.MatportRepositoryPath)) dialog.SelectedPath = _settings.MatportRepositoryPath;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var selected = dialog.SelectedPath;
        if (!File.Exists(Path.Combine(selected, "scripts", "play-foxhound.ps1")))
        {
            MessageBox.Show(this, T("Esta pasta não contém scripts/play-foxhound.ps1.", "This folder does not contain scripts/play-foxhound.ps1."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.MatportRepositoryPath = selected;
        Save(); RefreshHome();
        MessageBox.Show(this, T("Pasta do Matport salva.", "Matport folder saved."), "BRA VIce");
    }

    private void RunDependencyScript(string file)
    {
        var root = FindRepositoryRoot();
        if (root == null) { MessageBox.Show(this, T("Pasta do Matport não encontrada.", "Matport folder was not found."), "BRA VIce"); return; }
        var path = Path.Combine(root, file);
        if (!File.Exists(path)) { MessageBox.Show(this, $"Not found: {path}", "BRA VIce"); return; }
        Process.Start(new ProcessStartInfo(path) { WorkingDirectory = root, UseShellExecute = true });
    }

    private void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) { MessageBox.Show(this, T($"Ainda não existe: {path}", $"Does not exist yet: {path}"), "BRA VIce"); return; }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private void Save() => SettingsStore.Save(_settings);
}

internal sealed class GameEditForm : Form
{
    private readonly TextBox _name = new();
    private readonly TextBox _exe = new();
    private readonly TextBox _args = new();
    private readonly TextBox _working = new();
    private readonly TextBox _coverPath = new();
    private readonly ComboBox _console = new();
    private readonly ComboBox _dlss = new();
    private readonly CheckBox _frameGen = new();
    private readonly ComboBox _fgType = new();
    private readonly NumericUpDown _fgMultiplier = new();
    private readonly CheckBox _modMenu = new();

    public GameEditForm(GameEntry game, bool english)
    {
        Text = english ? "Game settings" : "Ajustes do jogo";
        Size = new Size(780, 760); MinimumSize = new Size(720, 720); StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Side; ForeColor = Theme.Text; Font = Theme.Ui(10F);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 3, RowCount = 13 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        for (int i = 0; i < 12; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(grid);

        AddRow(grid, 0, english ? "Name" : "Nome", _name, game.Name);
        AddRow(grid, 1, english ? "Executable" : "Executável", _exe, game.ExecutablePath, true);
        AddRow(grid, 2, english ? "Arguments" : "Argumentos", _args, game.Arguments);
        AddRow(grid, 3, english ? "Working folder" : "Pasta de trabalho", _working, game.WorkingDirectory, true);

        AddLabel(grid, 4, english ? "Console / resolution" : "Console / resolução");
        SetupCombo(_console, ["Series X", english ? "Series S (720p profile, lightest)" : "Series S (perfil 720p, mais leve)"]);
        _console.SelectedIndex = game.ConsoleProfile == "series-s" ? 1 : 0;
        grid.Controls.Add(_console, 1, 4); grid.SetColumnSpan(_console, 2);

        AddLabel(grid, 5, english ? "DLSS upscaling" : "Upscaling DLSS");
        SetupCombo(_dlss, ["DLAA", "Quality", "Balanced", "Performance", english ? "Off (game's own)" : "Desligado (o do jogo)"]);
        _dlss.SelectedIndex = game.DlssMode switch { "dlaa" => 0, "balanced" => 2, "performance" => 3, "off" => 4, _ => 1 };
        grid.Controls.Add(_dlss, 1, 5); grid.SetColumnSpan(_dlss, 2);

        AddLabel(grid, 6, english ? "Frame generation" : "Geração de quadros");
        _frameGen.Text = english ? "Enable frame generation" : "Ativar geração de quadros";
        _frameGen.Checked = game.FrameGeneration; _frameGen.AutoSize = true; _frameGen.ForeColor = Theme.Text;
        grid.Controls.Add(_frameGen, 1, 6); grid.SetColumnSpan(_frameGen, 2);

        AddLabel(grid, 7, english ? "Frame generation type" : "Tipo de geração");
        SetupCombo(_fgType, ["Auto", "NVIDIA DLSS", "AMD FSR 3"]);
        _fgType.SelectedIndex = game.FrameGenerationType switch { "dlss" => 1, "fsr" => 2, _ => 0 };
        _fgType.SelectedIndexChanged += (_, _) =>
        {
            // FidelityFX FSR 3 frame generation is 2x only.
            if (_fgType.SelectedIndex == 2) { _fgMultiplier.Value = 2; _fgMultiplier.Maximum = 2; }
            else _fgMultiplier.Maximum = 6;
        };
        grid.Controls.Add(_fgType, 1, 7); grid.SetColumnSpan(_fgType, 2);

        AddLabel(grid, 8, english ? "Frame multiplier" : "Multiplicador de quadros");
        _fgMultiplier.Minimum = 2; _fgMultiplier.Maximum = _fgType.SelectedIndex == 2 ? 2 : 6; _fgMultiplier.Value = _fgType.SelectedIndex == 2 ? 2 : Math.Clamp(game.FrameGenerationMultiplier, 2, 6);
        _fgMultiplier.Width = 110; _fgMultiplier.BackColor = Theme.Card; _fgMultiplier.ForeColor = Theme.Text;
        grid.Controls.Add(_fgMultiplier, 1, 8);

        var note = new Label { ForeColor = Theme.Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        note.Text = Gpu.DlssPossible
            ? (english ? "FSR 3 needs DLSS upscaling and supports 2x only. 3x/4x need an RTX 50."
                       : "FSR 3 precisa do upscaling DLSS e funciona só em 2x. 3x/4x precisam de RTX 50.")
            : (english ? $"{Gpu.Main}: DLSS and frame generation run on NVIDIA only; the game's own upscaler is used."
                       : $"{Gpu.Main}: DLSS e geração de quadros só rodam em NVIDIA; o jogo usa o upscaler dele.");
        grid.Controls.Add(note, 0, 9); grid.SetColumnSpan(note, 3);
        AddRow(grid, 10, english ? "Cover image" : "Imagem de capa", _coverPath, game.CoverPath, true);

        AddLabel(grid, 11, "Mod menu F11");
        _modMenu.Text = english ? "Enable cheats (back up your saves first)" : "Ativar cheats (faça backup dos saves antes)";
        _modMenu.Checked = game.ModMenu; _modMenu.AutoSize = true; _modMenu.ForeColor = Theme.Text;
        grid.Controls.Add(_modMenu, 1, 11); grid.SetColumnSpan(_modMenu, 2);

        bool matport = game.IsMatport || Path.GetFileNameWithoutExtension(game.ExecutablePath).Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
        foreach (Control control in new Control[] { _console, _dlss, _frameGen, _fgType, _fgMultiplier, _modMenu }) control.Enabled = matport;
        if (matport && !Gpu.DlssPossible) { _dlss.Enabled = _frameGen.Enabled = _fgType.Enabled = _fgMultiplier.Enabled = false; }
        if (!matport)
        {
            note.Text = english
                ? "Matport options apply only to game_scarlett_master.exe. This entry launches as a regular Windows game."
                : "As opções do Matport só valem para o game_scarlett_master.exe. Este jogo abre como um aplicativo Windows comum.";
        }

        var save = new PillButton { Text = english ? "Save" : "Salvar", Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Dock = DockStyle.Right, Width = 130 };
        save.Click += (_, _) =>
        {
            game.Name = _name.Text.Trim();
            game.ExecutablePath = _exe.Text.Trim();
            game.Arguments = _args.Text;
            game.WorkingDirectory = _working.Text.Trim();
            game.CoverPath = _coverPath.Text.Trim();
            game.IsMatport = Path.GetFileNameWithoutExtension(game.ExecutablePath).Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
            game.ConsoleProfile = _console.SelectedIndex == 1 ? "series-s" : "series-x";
            game.DlssMode = _dlss.SelectedIndex switch { 0 => "dlaa", 2 => "balanced", 3 => "performance", 4 => "off", _ => "quality" };
            game.FrameGeneration = _frameGen.Checked;
            game.FrameGenerationType = _fgType.SelectedIndex switch { 1 => "dlss", 2 => "fsr", _ => "auto" };
            game.FrameGenerationMultiplier = (int)_fgMultiplier.Value;
            game.ModMenu = _modMenu.Checked;
            DialogResult = DialogResult.OK;
            Close();
        };
        grid.Controls.Add(save, 2, 12);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    private static void AddLabel(TableLayoutPanel grid, int row, string label) =>
        grid.Controls.Add(new Label { Text = label, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, row);

    private static void SetupCombo(ComboBox combo, string[] items)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.FlatStyle = FlatStyle.Flat;
        combo.Items.AddRange(items);
        combo.Dock = DockStyle.Fill;
        combo.BackColor = Theme.Card;
        combo.ForeColor = Theme.Text;
    }

    private void AddRow(TableLayoutPanel grid, int row, string label, TextBox box, string value, bool browse = false)
    {
        AddLabel(grid, row, label);
        box.Text = value; box.Dock = DockStyle.Fill; box.BackColor = Theme.Card; box.ForeColor = Theme.Text; box.BorderStyle = BorderStyle.FixedSingle;
        grid.Controls.Add(box, 1, row);
        if (!browse) { grid.SetColumnSpan(box, 2); return; }
        var button = new PillButton { Text = "...", Dock = DockStyle.Fill, Radius = 8 };
        button.Click += (_, _) =>
        {
            if (row == 1)
            {
                using var d = new OpenFileDialog { Filter = "Applications (*.exe)|*.exe" };
                if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName;
            }
            else if (row == 10)
            {
                using var d = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp" };
                if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName;
            }
            else
            {
                using var d = new FolderBrowserDialog();
                if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
            }
        };
        grid.Controls.Add(button, 2, row);
    }
}
