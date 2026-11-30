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
    public static readonly Color Back = Color.FromArgb(9, 11, 20);
    public static readonly Color Side = Color.FromArgb(14, 17, 30);
    public static readonly Color Card = Color.FromArgb(22, 26, 44);
    public static readonly Color CardHover = Color.FromArgb(32, 37, 62);
    public static readonly Color Line = Color.FromArgb(40, 46, 74);
    public static readonly Color Text = Color.FromArgb(238, 241, 248);
    public static readonly Color Muted = Color.FromArgb(146, 156, 186);
    public static readonly Color Pink = Color.FromArgb(255, 64, 140);
    public static readonly Color Orange = Color.FromArgb(255, 146, 72);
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
internal sealed class Hero : Control
{
    private Image? _art;
    private GameEntry? _game;
    public string Kicker { get; set; } = "";
    public string Meta { get; set; } = "";
    public string Empty { get; set; } = "";

    public Hero()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Back;
    }

    public GameEntry? Game
    {
        get => _game;
        set { _game = value; _art?.Dispose(); _art = GameCard.LoadCover(value?.CoverPath); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using var path = Theme.Round(r, 22);
        g.SetClip(path);
        var tone = _game == null ? Theme.Pink : Theme.FromName(_game.Name);
        using (var bg = new LinearGradientBrush(r, Color.FromArgb(70, tone), Theme.Side, 20f)) g.FillRectangle(bg, r);
        if (_art != null) GameCard.DrawCover(g, _art, r);
        // Dark fade from the left, where the text is, and from the bottom.
        using (var fade = new LinearGradientBrush(r, Color.FromArgb(245, Theme.Back), Color.FromArgb(30, Theme.Back), 0f)) g.FillRectangle(fade, r);
        using (var low = new LinearGradientBrush(new RectangleF(0, r.Height * 0.55f, r.Width, r.Height * 0.45f + 1), Color.FromArgb(0, Theme.Back), Color.FromArgb(200, Theme.Back), 90f))
            g.FillRectangle(low, 0, r.Height * 0.55f, r.Width, r.Height * 0.45f + 1);
        // A soft glow in the accent colour.
        using (var glow = new GraphicsPath())
        {
            glow.AddEllipse(r.Width * 0.55f, -r.Height * 0.6f, r.Width * 0.7f, r.Height * 1.4f);
            using var pg = new PathGradientBrush(glow) { CenterColor = Color.FromArgb(60, Theme.Pink), SurroundColors = [Color.FromArgb(0, Theme.Pink)] };
            g.FillPath(pg, glow);
        }
        g.ResetClip();
        using (var edge = new Pen(Theme.Line, 1f)) g.DrawPath(edge, path);

        int x = 36;
        using var kicker = Theme.Ui(9f, FontStyle.Bold);
        using var title = Theme.Display(_game != null && _game.Name.Length > 18 ? 26f : 34f);
        using var meta = Theme.Ui(10.5f);
        if (_game == null)
        {
            TextRenderer.DrawText(g, "BRA VIce", title, new Point(x, 40), Theme.Text);
            TextRenderer.DrawText(g, Empty, meta, new Rectangle(x, 104, Width - 2 * x, 60), Theme.Muted, TextFormatFlags.WordBreak);
            return;
        }
        TextRenderer.DrawText(g, Kicker, kicker, new Point(x + 2, 30), Theme.Pink);
        TextRenderer.DrawText(g, _game.Name, title, new Rectangle(x, 50, Width - 2 * x, 64), Theme.Text, TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Meta, meta, new Rectangle(x + 2, 116, Width - 2 * x, 44), Theme.Muted, TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) { if (disposing) _art?.Dispose(); base.Dispose(disposing); }
}

public sealed class MainForm : Form
{
    private readonly LauncherSettings _settings = SettingsStore.Load();
    private readonly Hero _hero = new();
    private readonly FlowLayoutPanel _grid = new();
    private readonly Panel _library = new();
    private readonly Panel _tools = new();
    private readonly Panel _options = new();
    private readonly PillButton _play = new();
    private readonly PillButton _edit = new();
    private readonly PillButton _favorite = new();
    private readonly PillButton _remove = new();
    private readonly PillButton _add = new();
    private readonly Toggle _modMenu = new();
    private readonly Label _matportChips = new();
    private readonly Label _gridTitle = new();
    private readonly TextBox _search = new();
    private readonly List<PillButton> _nav = [];
    private readonly ComboBox _language = new();
    private readonly PillButton _langPt = new();
    private readonly PillButton _langEn = new();
    private GameEntry? _selected;

    private void SetLanguage(string language)
    {
        if (_settings.Language == language && _language.SelectedIndex == (language == "en" ? 1 : 0)) { ApplyLanguage(); return; }
        _settings.Language = language;
        Save();
        _language.SelectedIndex = language == "en" ? 1 : 0;
        ApplyLanguage();
    }

    private bool English => _settings.Language == "en";
    private string T(string pt, string en) => English ? en : pt;

    public MainForm()
    {
        Text = "BRA VIce";
        MinimumSize = new Size(1100, 700);
        Size = new Size(1320, 840);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(10f);
        DoubleBuffered = true;
        BuildInterface();
        _selected = _settings.Games.OrderByDescending(g => g.LastPlayedUtc).FirstOrDefault();
        ApplyLanguage();
        ShowPage(0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    // ---- layout ---------------------------------------------------------------------------

    private void BuildInterface()
    {
        var side = new Panel { Dock = DockStyle.Left, Width = 232, BackColor = Theme.Side, Padding = new Padding(18, 26, 18, 18) };
        side.Paint += (_, e) =>
        {
            var g = e.Graphics;
            Theme.Smooth(g);
            using var logo = Theme.Display(22f);
            using var brush = new LinearGradientBrush(new Rectangle(18, 22, 190, 40), Theme.Pink, Theme.Orange, 0f);
            g.DrawString("BRA VIce", logo, brush, 16, 22);
            using var sub = Theme.Ui(8f, FontStyle.Bold);
            TextRenderer.DrawText(g, "GAME HUB  ·  MATPORT", sub, new Point(21, 64), Theme.Muted);
            using var line = new Pen(Theme.Line);
            g.DrawLine(line, 232 - 1, 0, 232 - 1, side.Height);
        };
        string[] icons = ["▦", "⚙", "☰"];
        for (int i = 0; i < 3; i++)
        {
            int page = i;
            var b = new PillButton { Left = 16, Top = 108 + i * 52, Width = 198, Height = 44, Icon = icons[i], Radius = 12, Fill = Theme.Side };
            b.Click += (_, _) => ShowPage(page);
            _nav.Add(b);
            side.Controls.Add(b);
        }
        // Bottom of the sidebar: the card found and the language.
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 120, BackColor = Theme.Side };
        var gpuCard = new Label
        {
            Left = 0, Top = 0, Width = 196, Height = 44, Font = Theme.Ui(8.5f), BackColor = Theme.Side,
            Text = (Gpu.Vendor switch { "nvidia" => "● NVIDIA", "amd" => "● AMD", "intel" => "● INTEL", _ => "● GPU" }) + "\n" + Gpu.Main,
            ForeColor = Gpu.Vendor == "amd" ? Theme.Red : Gpu.Vendor == "nvidia" ? Theme.Green : Theme.Muted,
        };
        foot.Controls.Add(gpuCard);
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.FlatStyle = FlatStyle.Flat;
        _language.BackColor = Theme.Card;
        _language.ForeColor = Theme.Text;
        _language.Items.AddRange(["🌐  Português (Brasil)", "🌐  English"]);
        _language.SelectedIndex = English ? 1 : 0;
        _language.SetBounds(0, 60, 196, 30);
        _language.SelectedIndexChanged += (_, _) => SetLanguage(_language.SelectedIndex == 1 ? "en" : "pt-BR");
        foot.Controls.Add(_language);
        side.Controls.Add(foot);

        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Back, Padding = new Padding(28, 24, 28, 20) };
        foreach (var p in new[] { _library, _tools, _options }) { p.Dock = DockStyle.Fill; p.BackColor = Theme.Back; content.Controls.Add(p); }
        Controls.Add(content);
        Controls.Add(side);

        BuildLibrary();
        BuildTools();
        BuildOptions();
    }

    private void BuildLibrary()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 330, BackColor = Theme.Back, Padding = new Padding(0, 0, 0, 18) };
        _hero.Dock = DockStyle.Fill;
        top.Controls.Add(_hero);

        _play.FillTo = Theme.Orange; _play.Fill = Theme.Pink; _play.Ink = Color.White; _play.Radius = 14;
        _play.Font = Theme.Ui(13f, FontStyle.Bold); _play.Icon = "▶"; _play.Size = new Size(190, 54);
        _edit.Icon = "✎"; _favorite.Icon = "☆"; _remove.Icon = "✕"; _remove.Ink = Theme.Red;
        foreach (var b in new[] { _edit, _favorite, _remove }) b.Size = new Size(140, 46);
        _play.Click += (_, _) => LaunchSelected();
        _edit.Click += (_, _) => EditSelected();
        _favorite.Click += (_, _) => ToggleFavorite();
        _remove.Click += (_, _) => RemoveSelected();
        _modMenu.Width = 330;
        _modMenu.Changed += (_, _) => { if (_selected != null) { _selected.ModMenu = _modMenu.On; Save(); RefreshHero(); } };
        _matportChips.AutoSize = false; _matportChips.Size = new Size(620, 24); _matportChips.BackColor = Color.Transparent;
        _matportChips.ForeColor = Theme.Text; _matportChips.Font = Theme.Ui(9f, FontStyle.Bold);
        foreach (Control c in new Control[] { _play, _edit, _favorite, _remove, _modMenu, _matportChips }) _hero.Controls.Add(c);
        _hero.Resize += (_, _) => PlaceHeroButtons();

        var bar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Theme.Back };
        _gridTitle.SetBounds(0, 8, 400, 34);
        _gridTitle.Font = Theme.Ui(16f, FontStyle.Bold);
        _gridTitle.ForeColor = Theme.Text;
        _search.SetBounds(0, 12, 260, 30);
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.BackColor = Theme.Card;
        _search.ForeColor = Theme.Text;
        _search.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _search.TextChanged += (_, _) => RefreshGames();
        _add.Fill = Theme.Card; _add.Icon = "+"; _add.Size = new Size(190, 40); _add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _add.Click += (_, _) => AddGame();
        // Language, on the home screen itself: PT | EN.
        _langPt.Text = "PT"; _langEn.Text = "EN";
        foreach (var b in new[] { _langPt, _langEn }) { b.Size = new Size(52, 40); b.Radius = 10; b.Anchor = AnchorStyles.Top | AnchorStyles.Right; }
        _langPt.Click += (_, _) => SetLanguage("pt-BR");
        _langEn.Click += (_, _) => SetLanguage("en");
        bar.Controls.AddRange([_gridTitle, _search, _add, _langPt, _langEn]);
        bar.Resize += (_, _) =>
        {
            _langEn.Left = bar.Width - _langEn.Width; _langEn.Top = 6;
            _langPt.Left = _langEn.Left - _langPt.Width - 6; _langPt.Top = 6;
            _add.Left = _langPt.Left - _add.Width - 14; _add.Top = 6;
            _search.Left = _add.Left - _search.Width - 14;
        };

        _grid.Dock = DockStyle.Fill;
        _grid.AutoScroll = true;
        _grid.BackColor = Theme.Back;
        _grid.Padding = new Padding(0, 6, 0, 0);

        _library.Controls.Add(_grid);
        _library.Controls.Add(bar);
        _library.Controls.Add(top);
    }

    private void PlaceHeroButtons()
    {
        int x = 38, y = _hero.Height - 92;
        _play.Location = new Point(x, y);
        _edit.Location = new Point(_play.Right + 14, y + 4);
        _favorite.Location = new Point(_edit.Right + 10, y + 4);
        _remove.Location = new Point(_favorite.Right + 10, y + 4);
        _matportChips.Location = new Point(x + 2, y - 70);
        _modMenu.Location = new Point(x, y - 40);
    }

    private PillButton ToolButton(Panel into, string icon, int row, int col, EventHandler click)
    {
        var b = new PillButton { Icon = icon, Size = new Size(300, 56), Left = col * 318, Top = 70 + row * 72 };
        b.Click += click;
        into.Controls.Add(b);
        return b;
    }

    private readonly Label _toolsTitle = new(), _toolsNote = new(), _optionsTitle = new(), _optionsNote = new();
    private PillButton? _nvidia, _amd, _folder, _logs, _saves;

    private void BuildTools()
    {
        _toolsTitle.SetBounds(0, 0, 800, 44); _toolsTitle.Font = Theme.Ui(20f, FontStyle.Bold); _toolsTitle.ForeColor = Theme.Text;
        _tools.Controls.Add(_toolsTitle);
        _nvidia = ToolButton(_tools, "⬇", 0, 0, (_, _) => RunDependencyScript("Get-NVIDIA-DLSS.cmd"));
        _amd = ToolButton(_tools, "⬇", 0, 1, (_, _) => RunDependencyScript("Get-AMD-FSR.cmd"));
        _folder = ToolButton(_tools, "📁", 1, 0, (_, _) => ChooseMatportRepository());
        _logs = ToolButton(_tools, "🗎", 1, 1, (_, _) => OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs")));
        _saves = ToolButton(_tools, "💾", 2, 0, (_, _) => OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data", "7952987A", "saves")));
        _toolsNote.SetBounds(0, 300, 900, 160); _toolsNote.ForeColor = Theme.Muted; _toolsNote.Font = Theme.Ui(10f);
        _tools.Controls.Add(_toolsNote);
    }

    private void BuildOptions()
    {
        _optionsTitle.SetBounds(0, 0, 800, 44); _optionsTitle.Font = Theme.Ui(20f, FontStyle.Bold); _optionsTitle.ForeColor = Theme.Text;
        _optionsNote.SetBounds(0, 60, 900, 300); _optionsNote.ForeColor = Theme.Muted; _optionsNote.Font = Theme.Ui(10.5f);
        _options.Controls.AddRange([_optionsTitle, _optionsNote]);
    }

    private void ShowPage(int page)
    {
        _library.Visible = page == 0;
        _tools.Visible = page == 1;
        _options.Visible = page == 2;
        for (int i = 0; i < _nav.Count; i++)
        {
            _nav[i].Fill = i == page ? Theme.Card : Theme.Side;
            _nav[i].Ink = i == page ? Theme.Text : Theme.Muted;
            _nav[i].Invalidate();
        }
        if (page == 0) RefreshGames();
    }

    private void ApplyLanguage()
    {
        _langPt.Fill = English ? Theme.Card : Theme.Pink; _langPt.Ink = English ? Theme.Muted : Color.White; _langPt.Invalidate();
        _langEn.Fill = English ? Theme.Pink : Theme.Card; _langEn.Ink = English ? Color.White : Theme.Muted; _langEn.Invalidate();
        _nav[0].Text = T("Biblioteca", "Library");
        _nav[1].Text = T("Ferramentas", "Tools");
        _nav[2].Text = T("Sobre", "About");
        _play.Text = T("JOGAR", "PLAY");
        _edit.Text = T("Ajustes", "Settings");
        _remove.Text = T("Remover", "Remove");
        _add.Text = T("Adicionar jogo", "Add game");
        _gridTitle.Text = T("Sua biblioteca", "Your library");
        _modMenu.Text = T("Mod menu F11 (cheats)", "F11 mod menu (cheats)");
        _hero.Empty = T("Adicione um jogo para começar. Para o GTA VI, escolha o game_scarlett_master.exe: o BRA VIce reconhece e liga o Matport.",
                        "Add a game to start. For GTA VI pick game_scarlett_master.exe: BRA VIce recognises it and uses Matport.");
        _toolsTitle.Text = T("Ferramentas", "Tools");
        _nvidia!.Text = T("Baixar NVIDIA DLSS", "Get NVIDIA DLSS");
        _amd!.Text = T("Baixar AMD FSR", "Get AMD FSR");
        _folder!.Text = T("Pasta do Matport", "Matport folder");
        _logs!.Text = T("Abrir logs", "Open logs");
        _saves!.Text = T("Abrir saves", "Open saves");
        _toolsNote.Text = T(
            $"Placa detectada: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}).\n\n" +
            "NVIDIA: DLSS e geração de quadros funcionam (RTX 20 em diante; 3x/4x só RTX 50).\n" +
            "AMD/Intel: DLSS e a geração de quadros desta camada ficam desligados; o jogo usa o upscaler dele. " +
            "Com 16 GB de RAM use o perfil Series S.\n\nOs arquivos da NVIDIA e da AMD vêm dos repositórios oficiais e são conferidos antes do uso.",
            $"Detected card: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}).\n\n" +
            "NVIDIA: DLSS and frame generation work (RTX 20 and later; 3x/4x on RTX 50 only).\n" +
            "AMD/Intel: DLSS and this layer's frame generation stay off; the game uses its own upscaler. " +
            "With 16 GB of RAM use the Series S profile.\n\nNVIDIA and AMD files come from the official repositories and are verified before use.");
        _optionsTitle.Text = "BRA VIce 3";
        _optionsNote.Text = T(
            "Biblioteca de jogos com o Matport VI integrado.\n\n• Clique num jogo para vê-lo em destaque; duplo clique joga.\n" +
            "• Ajustes: console (Series X/S), DLSS, geração de quadros e capa.\n• Mod menu F11: só liga quando você ativa, por jogo.\n" +
            "• No jogo: F1 abre as opções, F3 mostra o FPS, F11 o mod menu.\n\nNenhum arquivo do jogo vem com o lançador.",
            "Game library with Matport VI built in.\n\n• Click a game to feature it; double-click plays.\n" +
            "• Settings: console (Series X/S), DLSS, frame generation and cover.\n• F11 mod menu: only on when you enable it, per game.\n" +
            "• In game: F1 opens the options, F3 shows FPS, F11 the mod menu.\n\nNo game files ship with the launcher.");
        RefreshGames();
    }

    // ---- library --------------------------------------------------------------------------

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
            card.DoubleClick += (_, _) => { Select(game); LaunchSelected(); };
            _grid.Controls.Add(card);
        }
        _grid.ResumeLayout();
        RefreshHero();
    }

    private void Select(GameEntry game)
    {
        _selected = game;
        foreach (GameCard c in _grid.Controls) { c.Picked = ReferenceEquals(c.Game, game); c.Invalidate(); }
        RefreshHero();
    }

    private void RefreshHero()
    {
        var game = _selected;
        _hero.Game = game;
        bool has = game != null;
        foreach (Control c in new Control[] { _play, _edit, _favorite, _remove }) c.Visible = has;
        bool matport = game?.IsMatport == true;
        _modMenu.Visible = _matportChips.Visible = matport;
        if (game == null) { _hero.Invalidate(); return; }
        _favorite.Text = game.Favorite ? T("Favorito", "Favourite") : T("Favoritar", "Favourite");
        _favorite.Icon = game.Favorite ? "★" : "☆";
        _favorite.Ink = game.Favorite ? Theme.Orange : Theme.Text;
        _hero.Kicker = matport ? T("MATPORT VI  ·  XBOX SERIES NO PC", "MATPORT VI  ·  XBOX SERIES ON PC") : T("JOGO DE PC", "PC GAME");
        var last = game.LastPlayedUtc?.ToLocalTime().ToString("g") ?? T("nunca", "never");
        _hero.Meta = T($"Última vez: {last}   ·   {game.LaunchCount} aberturas", $"Last played: {last}   ·   {game.LaunchCount} launches");
        if (matport)
        {
            _modMenu.On = game.ModMenu;
            string dlss = Gpu.DlssPossible ? (game.DlssMode == "off" ? "DLSS OFF" : "DLSS " + game.DlssMode.ToUpperInvariant()) : T("UPSCALER DO JOGO", "GAME UPSCALER");
            string fg = Gpu.DlssPossible && game.FrameGeneration ? $"FG {game.FrameGenerationMultiplier}X {game.FrameGenerationType.ToUpperInvariant()}" : "FG OFF";
            _matportChips.Text = $"{(game.ConsoleProfile == "series-s" ? "SERIES S 720P" : "SERIES X")}   ·   {dlss}   ·   {fg}   ·   {Gpu.Vendor.ToUpperInvariant()}";
        }
        PlaceHeroButtons();
        _hero.Invalidate();
    }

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
            // What ran best: Series S 720p, DLSS performance and frame generation 2x on NVIDIA; Series S
            // with the game's own upscaler on AMD.
            game.ConsoleProfile = "series-s";
            game.DlssMode = Gpu.DlssPossible ? "performance" : "off";
            game.FrameGeneration = Gpu.DlssPossible;
        }
        _settings.Games.Add(game);
        _selected = game;
        Save(); RefreshGames();
    }

    private void EditSelected()
    {
        var game = _selected;
        if (game == null) return;
        using var dialog = new GameEditForm(game, English);
        if (dialog.ShowDialog(this) == DialogResult.OK) { Save(); RefreshGames(); }
    }

    private void RemoveSelected()
    {
        var game = _selected;
        if (game == null) return;
        var answer = MessageBox.Show(this, T($"Remover {game.Name} da biblioteca? Os arquivos do jogo não serão apagados.", $"Remove {game.Name} from your library? Game files will not be deleted."), "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        _settings.Games.Remove(game);
        _selected = _settings.Games.FirstOrDefault();
        Save(); RefreshGames();
    }

    private void ToggleFavorite()
    {
        if (_selected == null) return;
        _selected.Favorite = !_selected.Favorite;
        Save(); RefreshGames();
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
            Save(); RefreshGames();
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
        Save();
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
