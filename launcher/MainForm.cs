using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MatportLauncher;

/// <summary>Colours, Poppins fonts, assets and drawing helpers (BRA VIce Borderless Modern theme).</summary>
internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(11, 12, 16);
    public static readonly Color Ink = Color.FromArgb(16, 18, 25);
    public static readonly Color Side = Color.FromArgb(14, 16, 22);
    public static readonly Color Card = Color.FromArgb(20, 23, 31);
    public static readonly Color CardHover = Color.FromArgb(31, 36, 49);
    public static readonly Color Glass = Color.FromArgb(255, 20, 23, 31);
    public static readonly Color Line = Color.Transparent;
    public static readonly Color Text = Color.FromArgb(245, 247, 252);
    public static readonly Color Muted = Color.FromArgb(148, 158, 179);
    public static readonly Color Pink = Color.FromArgb(244, 63, 114);
    public static readonly Color Orange = Color.FromArgb(245, 158, 66);
    public static readonly Color Purple = Color.FromArgb(139, 92, 246);
    public static readonly Color Cyan = Color.FromArgb(56, 189, 248);
    public static readonly Color Green = Color.FromArgb(52, 211, 153);
    public static readonly Color Red = Color.FromArgb(248, 113, 113);

    private static readonly string FontRegular = ResolveFont("Poppins", "Inter", "Segoe UI");
    private static readonly string FontSemiBold = ResolveFont("Poppins SemiBold", "Poppins Medium", "Poppins", "Segoe UI Semibold", "Segoe UI");
    private static readonly string FontBold = ResolveFont("Poppins Bold", "Poppins SemiBold", "Poppins", "Segoe UI");
    private static readonly Dictionary<string, Image?> AssetCache = new(StringComparer.OrdinalIgnoreCase);

    private static string ResolveFont(params string[] candidates)
    {
        try
        {
            using var fc = new InstalledFontCollection();
            foreach (var want in candidates)
                if (fc.Families.Any(f => f.Name.Equals(want, StringComparison.OrdinalIgnoreCase))) return want;
        }
        catch { }
        return "Segoe UI";
    }

    public static Image? Asset(string fileName)
    {
        if (AssetCache.TryGetValue(fileName, out var cached)) return cached;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "assets", fileName);
            if (!File.Exists(path)) { AssetCache[fileName] = null; return null; }
            using var raw = Image.FromFile(path);
            var bmp = new Bitmap(raw);
            AssetCache[fileName] = bmp;
            return bmp;
        }
        catch { AssetCache[fileName] = null; return null; }
    }

    public static Font Ui(float size, FontStyle style = FontStyle.Regular)
    {
        if ((style & FontStyle.Bold) != 0 && FontSemiBold != FontRegular)
            return new Font(FontSemiBold, size, style & ~FontStyle.Bold);
        return new Font(FontRegular, size, style);
    }

    public static Font Display(float size) => new(FontBold, size, FontBold == FontRegular ? FontStyle.Bold : FontStyle.Regular);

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
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
    }

    public static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static Color FromName(string name)
    {
        int h = 17;
        foreach (char c in name) h = unchecked(h * 31 + c);
        Color[] picks = [Pink, Orange, Purple, Cyan, Color.FromArgb(230, 70, 200), Color.FromArgb(255, 90, 90)];
        return picks[(int)((uint)h % picks.Length)];
    }

    public static string Initials(string name) =>
        string.Concat(name.Split(' ', '_', '-').Where(w => w.Length > 0).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    /// <summary>Text centred in a box, drawn with GDI+ (it sits on see-through fills).</summary>
    public static void Centre(Graphics g, string text, Font font, Color color, RectangleF box)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, brush, box, format);
    }

    /// <summary>Dark title bar and, on Windows 11, the Mica backdrop.</summary>
    public static void DarkTitleBar(IntPtr handle)
    {
        try
        {
            int on = 1;
            DwmSetWindowAttribute(handle, 20, ref on, sizeof(int));
        }
        catch { /* older Windows: plain title bar */ }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>Something that moves a little each tick of <see cref="Anim"/> until it rests.</summary>
internal interface IAnimated
{
    /// <summary>One step of <paramref name="dt"/> seconds; false once at rest.</summary>
    bool Step(float dt);
}

/// <summary>One timer for every small animation (hover, press, toggles), running only while one moves.</summary>
internal static class Anim
{
    private static readonly System.Windows.Forms.Timer Clock = new() { Interval = 15 };
    private static readonly HashSet<IAnimated> Live = [];
    private static readonly Stopwatch Watch = Stopwatch.StartNew();
    private static double _last;

    static Anim()
    {
        Clock.Tick += (_, _) =>
        {
            double now = Watch.Elapsed.TotalSeconds;
            float dt = (float)Math.Clamp(now - _last, 0.001, 0.05);
            _last = now;
            foreach (var a in Live.ToList())
                if (!a.Step(dt)) Live.Remove(a);
            if (Live.Count == 0) Clock.Stop();
        };
    }

    public static void Run(IAnimated a)
    {
        Live.Add(a);
        if (!Clock.Enabled) { _last = Watch.Elapsed.TotalSeconds; Clock.Start(); }
    }

    /// <summary>Moves <paramref name="v"/> toward <paramref name="target"/> at <paramref name="speed"/> per second.</summary>
    public static float Toward(float v, float target, float speed, float dt)
    {
        float step = speed * dt;
        return Math.Abs(target - v) <= step ? target : v + Math.Sign(target - v) * step;
    }

    public static float Ease(float t) => 1f - (float)Math.Pow(1f - Math.Clamp(t, 0f, 1f), 3);
}

#if LEGACY_MAINFORM
/// <summary>
/// The window's backdrop: the images of the backgrounds folders (or a sunset drawn here), each
/// cut to the window once, sliding to the next every few seconds; and a blurred copy of the
/// same for the glass cards. Between slides nothing runs, and while the game runs or the window
/// is minimised nothing runs at all.
/// </summary>
internal sealed class Stage : Panel
{
    private sealed class Slide
    {
        public string? Path;
        public Bitmap? Source;
        public Bitmap? Fitted, Blurred;
        /// Shown whole at the right, the rest black (a name with "-direita" or "-right"), not cut to cover.
        public bool Right;
    }

    private readonly List<Slide> _slides = [];
    private int _index, _next = -1;
    private float _t = 1f;
    private Bitmap? _sharp, _blur;
    private readonly System.Windows.Forms.Timer _every = new() { Interval = 9000 };
    private readonly System.Windows.Forms.Timer _frame = new() { Interval = 20 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AuroraRenderer _aurora = new();
    private Bitmap? _canvas;
    private double _lastAurora;
    private bool _paused;
    public const int RailWidth = 76, TopHeight = 72;
    public event EventHandler? SlideChanged;
    public Action<bool>? AuroraTicked;
    public Action<Graphics>? OverlayPaint;

    public AuroraRenderer Renderer => _aurora;

    public Stage()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Back;
        _frame.Tick += (_, _) => TickAurora();
        _frame.Start();
    }

    private void UpdateCanvas() { }

    private void TickAurora()
    {
        if (_paused || !Visible || ClientSize.Width < 10 || ClientSize.Height < 10) { _lastAurora = 0; return; }
        double now = _clock.Elapsed.TotalSeconds;
        float dt = _lastAurora > 0 ? (float)Math.Clamp(now - _lastAurora, 0.001, 0.05) : 0.020f;
        _lastAurora = now;
        var pt = PointToClient(Cursor.Position);
        bool inside = ClientRectangle.Contains(pt);
        _aurora.SetPointer(pt.X, pt.Y, ClientSize.Width, ClientSize.Height, inside);
        _aurora.Step(dt, ClientSize.Width, ClientSize.Height);
        if (_aurora.FullFrameDirty)
        {
            Invalidate(false);
        }
        else
        {
            // Seamless full-width Aurora band (y >= 0.16*h -> zero horizontal clip and zero cutout!)
            int auroraTop = _aurora.AuroraTopY;
            Invalidate(new Rectangle(0, auroraTop, ClientSize.Width, ClientSize.Height - auroraTop), false);
        }
        AuroraTicked?.Invoke(_aurora.FullFrameDirty);
    }

    public void DrawAurora(Graphics g, Rectangle area, Point dest)
    {
        DrawBackdrop(g, _aurora.Frame, area, dest);
    }

    public void DrawBlurred(Graphics g, Rectangle area, Point dest)
    {
        DrawBackdrop(g, _aurora.BlurredFrame ?? _aurora.Frame, area, dest);
    }

    private void DrawBackdrop(Graphics g, Bitmap? bmp, Rectangle area, Point dest)
    {
        if (area.Width <= 0 || area.Height <= 0) return;
        if (bmp == null || ClientSize.Width < 1 || ClientSize.Height < 1)
        {
            using var b = new SolidBrush(Theme.Back);
            g.FillRectangle(b, new Rectangle(dest, area.Size));
            return;
        }
        try
        {
            int x0 = Math.Clamp(area.X, 0, Math.Max(0, bmp.Width - 1));
            int y0 = Math.Clamp(area.Y, 0, Math.Max(0, bmp.Height - 1));
            int sw = Math.Clamp(area.Width, 1, bmp.Width - x0);
            int sh = Math.Clamp(area.Height, 1, bmp.Height - y0);
            // 1:1 BitBlt from full-size Format32bppPArgb frame — zero GDI+ resampling!
            var prevComp = g.CompositingMode;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(bmp, new Rectangle(dest.X, dest.Y, sw, sh), new Rectangle(x0, y0, sw, sh), GraphicsUnit.Pixel);
            g.CompositingMode = prevComp;
        }
        catch
        {
            using var b = new SolidBrush(Theme.Back);
            g.FillRectangle(b, new Rectangle(dest, area.Size));
        }
    }

    public int Count => _slides.Count;
    public int Index => _next >= 0 ? _next : _index;

    /// <summary>Where background images are read from: next to the launcher, the port folder, and the user's own.</summary>
    public static IEnumerable<string> Folders(string? port)
    {
        yield return System.IO.Path.Combine(AppContext.BaseDirectory, "backgrounds");
        if (!string.IsNullOrWhiteSpace(port)) yield return System.IO.Path.Combine(port, "launcher", "backgrounds");
        yield return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MatportVI", "backgrounds");
    }

    public string? PortFolder { get; set; }

    /// <summary>The user's own folder for background images.</summary>
    public static string UserFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MatportVI", "backgrounds");

    private const string AssetsApi = "https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/tags/launcher-assets";

    private static List<string> Images(string? port) =>
        Folders(port).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d))
            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(_ => Random.Shared.Next()).Take(16).ToList();

    /// <summary>An image named to be shown whole at the right ("-direita" or "-right" in its name).</summary>
    private static bool ShownRight(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return name.Contains("-direita", StringComparison.OrdinalIgnoreCase) || name.Contains("-right", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The project's background images (the launcher-assets release) into <see cref="UserFolder"/>:
    /// each one checked to be an image before it is kept. False when nothing came (offline, say).
    /// </summary>
    private static bool FetchDefaults()
    {
        try
        {
            Directory.CreateDirectory(UserFolder);
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BRA-VIce-launcher");
            var json = http.GetStringAsync(AssetsApi).GetAwaiter().GetResult();
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            bool any = false;
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = System.IO.Path.GetFileName(asset.GetProperty("name").GetString() ?? "");
                var url = asset.GetProperty("browser_download_url").GetString();
                bool image = name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                if (url == null || !image || !url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) continue;
                var target = System.IO.Path.Combine(UserFolder, name);
                if (File.Exists(target)) continue;
                var bytes = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                if (bytes.Length == 0 || bytes.Length > 15_000_000) continue;
                using (var ms = new MemoryStream(bytes))
                using (Image.FromStream(ms)) { }
                File.WriteAllBytes(target, bytes);
                any = true;
            }
            return any;
        }
        catch { return false; }
    }

    /// <summary>Keeps the live GTA VI Aurora running cleanly (no background images).</summary>
    public void Reload()
    {
        _every.Stop();
        if (!_paused && !_frame.Enabled) _frame.Start();
        Invalidate(false);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Reload(); }

    private static Bitmap? LoadScaled(string path)
    {
        try
        {
            using var src = Image.FromFile(path);
            float s = Math.Min(1f, Math.Max(1920f / src.Width, 1080f / src.Height));
            var b = new Bitmap(Math.Max(1, (int)(src.Width * s)), Math.Max(1, (int)(src.Height * s)), PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(b);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, 0, 0, b.Width, b.Height);
            return b;
        }
        catch { return null; }
    }

    /// <summary>An original Leonida sunset: sky, sun, sea and palms, drawn here (no image needed).</summary>
    private static Bitmap Sunset(int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float horizon = h * 0.64f;
        using (var sky = new LinearGradientBrush(new RectangleF(0, 0, w, horizon + 1), Color.FromArgb(40, 16, 90), Color.FromArgb(255, 120, 90), 90f))
        {
            sky.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(24, 10, 60), Color.FromArgb(110, 30, 140), Color.FromArgb(240, 70, 140), Color.FromArgb(255, 150, 80)],
                Positions = [0f, 0.4f, 0.75f, 1f],
            };
            g.FillRectangle(sky, 0, 0, w, horizon + 1);
        }
        // The sun, with the bands of a retro sunset.
        var sun = new RectangleF(w * 0.62f - h * 0.2f, horizon - h * 0.34f, h * 0.4f, h * 0.4f);
        using (var sunBrush = new LinearGradientBrush(sun, Color.FromArgb(255, 236, 120), Color.FromArgb(255, 70, 140), 90f))
            g.FillEllipse(sunBrush, sun);
        using (var band = new SolidBrush(Color.FromArgb(255, 150, 60, 130)))
            for (int i = 0; i < 6; i++)
            {
                float y = sun.Y + sun.Height * (0.55f + i * 0.075f);
                g.FillRectangle(band, sun.X, y, sun.Width, 3 + i * 1.6f);
            }
        using (var sea = new LinearGradientBrush(new RectangleF(0, horizon, w, h - horizon), Color.FromArgb(70, 30, 110), Color.FromArgb(14, 8, 30), 90f))
            g.FillRectangle(sea, 0, horizon, w, h - horizon);
        using (var glint = new SolidBrush(Color.FromArgb(120, 255, 170, 110)))
            for (int i = 0; i < 14; i++)
            {
                float y = horizon + 10 + i * i * 2.4f;
                float half = sun.Width * (0.45f - i * 0.025f);
                g.FillRectangle(glint, sun.X + sun.Width / 2 - half, y, half * 2, 2 + i * 0.3f);
            }
        // Palms in silhouette.
        using var dark = new SolidBrush(Color.FromArgb(10, 4, 20));
        void Palm(float x, float baseY, float height, float lean)
        {
            using var trunk = new Pen(dark.Color, height * 0.035f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var top = new PointF(x + lean, baseY - height);
            g.DrawBezier(trunk, new PointF(x, baseY), new PointF(x + lean * 0.2f, baseY - height * 0.4f), new PointF(x + lean * 0.8f, baseY - height * 0.75f), top);
            for (int i = 0; i < 7; i++)
            {
                double a = Math.PI * (0.95 + i * 0.18);
                float len = height * (0.42f + (i % 2) * 0.08f);
                var tip = new PointF(top.X + (float)Math.Cos(a) * len, top.Y + (float)Math.Sin(a) * len * 0.45f + len * 0.25f);
                var mid = new PointF((top.X + tip.X) / 2, Math.Min(top.Y, tip.Y) - len * 0.18f);
                using var leaf = new GraphicsPath();
                leaf.AddBezier(top, mid, mid, tip);
                leaf.AddBezier(tip, new PointF(mid.X, mid.Y + len * 0.12f), new PointF(mid.X, mid.Y + len * 0.12f), top);
                g.FillPath(dark, leaf);
            }
        }
        Palm(w * 0.08f, h * 1.02f, h * 0.72f, w * 0.05f);
        Palm(w * 0.2f, h * 1.02f, h * 0.55f, -w * 0.02f);
        Palm(w * 0.9f, h * 1.02f, h * 0.66f, -w * 0.06f);
        g.FillRectangle(dark, 0, h * 0.92f, w, h * 0.08f);
        return b;
    }

    /// <summary>The slide cut to the window (cover) and its blurred copy, made once per size.</summary>
    private void Fit(Slide s)
    {
        int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
        if (s.Source == null || (s.Fitted != null && s.Fitted.Width == w && s.Fitted.Height == h)) return;
        s.Fitted?.Dispose(); s.Blurred?.Dispose();
        s.Fitted = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(s.Fitted))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (s.Right) ContainRight(g, s.Source, new RectangleF(0, 0, w, h));
            else Cover(g, s.Source, new RectangleF(0, 0, w, h));
        }
        // Blur: down to a sixteenth, then back up with bilinear filtering.
        using var small = new Bitmap(Math.Max(1, w / 16), Math.Max(1, h / 16), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(s.Fitted, 0, 0, small.Width, small.Height);
        }
        s.Blurred = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(s.Blurred))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(small, new Rectangle(0, 0, w, h));
        }
    }

    /// <summary>
    /// The whole image in the free space at the right of the window, the rest black: right of the
    /// main card (which ends some 830 pixels in), below the "updates" button (180 down) and above
    /// the Pix card (260 from the bottom), so nothing of the interface covers it.
    /// </summary>
    public static void ContainRight(Graphics g, Image image, RectangleF into)
    {
        g.Clear(Color.Black);
        const float left = 830f, top = 180f, bottom = 260f, right = 20f;
        var free = new RectangleF(into.X + left, into.Y + top, into.Width - left - right, into.Height - top - bottom);
        if (free.Width < 120 || free.Height < 120)
        {
            // A window too small for that: the right half, whole.
            free = new RectangleF(into.X + into.Width / 2, into.Y, into.Width / 2, into.Height);
        }
        float scale = Math.Min(free.Width / image.Width, free.Height / image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        g.DrawImage(image, free.Right - w, free.Y + (free.Height - h) / 2, w, h);
    }

    public static void Cover(Graphics g, Image image, RectangleF into)
    {
        float scale = Math.Max(into.Width / image.Width, into.Height / image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        g.DrawImage(image, into.X + (into.Width - w) / 2, into.Y + (into.Height - h) / 2, w, h);
    }

    /// <summary>The frame shown: the slide (two while sliding), darkened where the text is.</summary>
    private void Compose(bool final)
    {
        int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
        if (_sharp == null || _sharp.Width != w || _sharp.Height != h)
        {
            _sharp?.Dispose(); _blur?.Dispose();
            _sharp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _blur = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        using var gs = Graphics.FromImage(_sharp);
        using var gb = Graphics.FromImage(_blur);
        gs.CompositingMode = gb.CompositingMode = CompositingMode.SourceCopy;
        gs.Clear(Theme.Back); gb.Clear(Theme.Back);
        if (_slides.Count > 0)
        {
            var cur = _slides[_index];
            float e = Anim.Ease(_t);
            if (_next >= 0)
            {
                var nxt = _slides[_next];
                int outX = (int)(-e * w * 0.3f), inX = (int)(w * (1 - e));
                Draw(gs, cur.Fitted, outX); Draw(gb, cur.Blurred, outX);
                Draw(gs, nxt.Fitted, inX); Draw(gb, nxt.Blurred, inX);
            }
            else { Draw(gs, cur.Fitted, 0); Draw(gb, cur.Blurred, 0); }
        }
        gs.CompositingMode = gb.CompositingMode = CompositingMode.SourceOver;
        // Cinematic vignette: deep obsidian fade from left, top, and bottom so hero art pops on the right.
        using (var left = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(238, Theme.Back), Color.FromArgb(25, Theme.Back), 0f))
        {
            left.InterpolationColors = new ColorBlend(3)
            {
                Colors = [Color.FromArgb(242, Theme.Back), Color.FromArgb(165, Theme.Back), Color.FromArgb(25, Theme.Back)],
                Positions = [0f, 0.56f, 1f],
            };
            gs.FillRectangle(left, 0, 0, w, h);
        }
        using (var topFade = new LinearGradientBrush(new Rectangle(0, 0, w, TopHeight + 60), Color.FromArgb(190, Theme.Back), Color.FromArgb(0, Theme.Back), 90f))
            gs.FillRectangle(topFade, 0, 0, w, TopHeight + 60);
        using (var low = new LinearGradientBrush(new Rectangle(0, h / 2, w, h / 2 + 1), Color.FromArgb(0, Theme.Back), Color.FromArgb(225, Theme.Back), 90f))
            gs.FillRectangle(low, 0, h / 2, w, h / 2 + 1);
        using (var veil = new SolidBrush(Color.FromArgb(145, Theme.Back))) gb.FillRectangle(veil, 0, 0, w, h);
    }

    private static void Draw(Graphics g, Bitmap? b, int x)
    {
        if (b != null) g.DrawImageUnscaled(b, x, 0);
    }

    /// <summary>To the next (+1) or previous (-1) slide, sliding.</summary>
    public void Next(int step)
    {
        if (_slides.Count < 2 || _paused) return;
        if (_next >= 0) { _index = _next; _next = -1; }
        _next = ((_index + step) % _slides.Count + _slides.Count) % _slides.Count;
        Fit(_slides[_next]);
        _t = 0f;
        _clock.Restart();
        _frame.Start();
        _every.Stop(); _every.Start();
        SlideChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Tick()
    {
        _t = (float)(_clock.Elapsed.TotalSeconds / 0.9);
        if (_t >= 1f)
        {
            _t = 1f;
            var old = _slides[_index];
            _index = _next; _next = -1;
            _frame.Stop();
            // Only the slide shown keeps its cut copies.
            if (!ReferenceEquals(old, _slides[_index])) { old.Fitted?.Dispose(); old.Blurred?.Dispose(); old.Fitted = old.Blurred = null; }
        }
        Compose(_next < 0);
        Invalidate(true);
    }

    /// <summary>Stops Aurora animation (game running, window minimised) or resumes it.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) { _frame.Stop(); _lastAurora = 0; }
            else { _lastAurora = 0; _frame.Start(); }
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientSize.Width >= 10 && ClientSize.Height >= 10 && !_paused)
        {
            _aurora.Step(0.016f, ClientSize.Width, ClientSize.Height);
            UpdateCanvas();
            Invalidate(false);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        var clip = e.ClipRectangle.IsEmpty ? ClientRectangle : e.ClipRectangle;
        DrawAurora(g, clip, clip.Location);
        // Frosted Liquid Glass left rail over MorphSlider + Aurora — zero borders, zero lines.
        if (clip.X < RailWidth)
        {
            var railClip = new Rectangle(0, clip.Y, Math.Min(RailWidth, clip.Right), clip.Height);
            if (railClip.Width > 0 && railClip.Height > 0)
            {
                DrawBlurred(g, railClip, railClip.Location);
                using var side = new SolidBrush(Color.FromArgb(156, 12, 14, 22));
                g.FillRectangle(side, railClip);
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        OverlayPaint?.Invoke(e.Graphics);
        base.OnPaint(e);
    }

    public void Glass(Graphics g, Rectangle area, Color tint, Point? at = null)
    {
        var dest = at ?? area.Location;
        DrawBlurred(g, area, dest);
        using var b = new SolidBrush(Color.FromArgb(136, 13, 16, 26));
        g.FillRectangle(b, new Rectangle(dest, area.Size));
    }

    public void Sharp(Graphics g, Rectangle area, Point at)
    {
        DrawAurora(g, area, at);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _every.Dispose(); _frame.Dispose(); _aurora.Dispose(); _canvas?.Dispose();
            foreach (var s in _slides) { s.Source?.Dispose(); s.Fitted?.Dispose(); s.Blurred?.Dispose(); }
            _sharp?.Dispose(); _blur?.Dispose();
        }
        base.Dispose(disposing);
    }
}

#endif
#if LEGACY_MAINFORM
/// <summary>Borderless Liquid Glass surface over the live MorphSlider + GTA VI Aurora backdrop.</summary>
internal class GlassCard : Panel
{
    public float Radius { get; set; } = 18;
    public Color Tint { get; set; } = Color.FromArgb(132, 12, 15, 24);
    public bool Accent { get; set; }
    public int Dividers { get; set; }
    public bool TransparentSurface { get; set; }
    /// <summary>When true, renders real-time frosted Liquid Glass (live blurred backdrop + dark obsidian tint + soft volumetric sheen, zero borders).</summary>
    public bool LiquidGlass { get; set; }
    /// <summary>When true, skips live backdrop compositing and paints fast solid Theme.Card (used for full-page non-Home tabs).</summary>
    public bool SolidSurface { get; set; }
    /// <summary>Atomic custom painting inside the card's single double-buffered pass (zero child-HWND flicker!).</summary>
    public Action<Graphics>? CustomPaint { get; set; }

    public GlassCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Back;
    }

    private (Stage? Stage, Point Offset) FindStageOffset()
    {
        int ox = Left, oy = Top;
        for (Control? c = Parent; c != null; c = c.Parent)
        {
            if (c is Stage s) return (s, new Point(ox, oy));
            ox += c.Left; oy += c.Top;
        }
        return (null, Point.Empty);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        var g = e.Graphics;
        if (SolidSurface)
        {
            if (Parent is GlassCard parentCard)
            {
                g.Clear(parentCard.Tint.A == 255 ? parentCard.Tint : Theme.Card);
            }
            else
            {
                var (st, org) = FindStageOffset();
                var cl = e.ClipRectangle.IsEmpty ? ClientRectangle : e.ClipRectangle;
                if (st != null) st.DrawAurora(g, new Rectangle(org.X + cl.X, org.Y + cl.Y, cl.Width, cl.Height), cl.Location);
                else g.Clear(Theme.Back);
            }
            Theme.Smooth(g);
            var sr = new RectangleF(0, 0, Width - 1, Height - 1);
            using var sp = Theme.Round(sr, Radius);
            using var sb = new SolidBrush(Tint.A == 255 ? Tint : Theme.Card);
            g.FillPath(sb, sp);
            return;
        }
        var (stage, origin) = FindStageOffset();
        var clip = e.ClipRectangle.IsEmpty ? ClientRectangle : e.ClipRectangle;
        if (stage != null)
            stage.DrawAurora(g, new Rectangle(origin.X + clip.X, origin.Y + clip.Y, clip.Width, clip.Height), clip.Location);
        else
            g.Clear(Theme.Back);

        if (TransparentSurface) return;
        Theme.Smooth(g);
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using var path = Theme.Round(r, Radius);

        if (LiquidGlass && stage != null)
        {
            var state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            // 1. Live frosted blur sampled directly from MorphSlider + Aurora (1:1 zero-lag blit)
            stage.DrawBlurred(g, new Rectangle(origin.X + clip.X, origin.Y + clip.Y, clip.Width, clip.Height), clip.Location);
            // 2. Translucent obsidian glass tint — transparent enough to showcase live motion, dark enough for high text contrast
            using (var tintBrush = new SolidBrush(Tint))
                g.FillRectangle(tintBrush, clip);
            // 3. Soft volumetric Liquid Glass specular top sheen (no borders or strokes!)
            float sheenH = MathF.Max(28f, Height * 0.40f);
            using (var topSheen = new LinearGradientBrush(
                new RectangleF(0, 0, Width, sheenH),
                Color.FromArgb(20, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255),
                90f))
            {
                g.FillRectangle(topSheen, 0, 0, Width, sheenH);
            }
            // 4. Subtle cool ambient lower glass depth
            float lowH = MathF.Max(18f, Height * 0.22f);
            using (var lowGlow = new LinearGradientBrush(
                new RectangleF(0, Height - lowH, Width, lowH),
                Color.FromArgb(0, 175, 195, 255),
                Color.FromArgb(14, 175, 195, 255),
                90f))
            {
                g.FillRectangle(lowGlow, 0, Height - lowH, Width, lowH);
            }
            g.Restore(state);
            return;
        }

        using var b = new SolidBrush(Tint);
        g.FillPath(b, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        CustomPaint?.Invoke(e.Graphics);
        base.OnPaint(e);
    }
}

#endif
/// <summary>Smooth GDI+ anti-aliased Poppins label drawn cleanly over translucent surfaces (zero GDI pixelation or flicker).</summary>
internal sealed class Caption : Control
{
    public Caption(float size, FontStyle style = FontStyle.Regular, Color? color = null)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = Theme.Ui(size, style);
        ForeColor = color ?? Theme.Text;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnForeColorChanged(EventArgs e) { Invalidate(); base.OnForeColorChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (string.IsNullOrEmpty(Text)) return;
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var brush = new SolidBrush(ForeColor);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(Text, Font, brush, new RectangleF(0, 0, Width, Height), fmt);
    }
}

/// <summary>A thin sunset bar for the shader preparation (0..1); hidden when there is none.</summary>
internal sealed class PrepBar : Control
{
    private float _done;
    public PrepBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Visible = false;
    }

    public float Done
    {
        get => _done;
        set { var v = Math.Clamp(value, 0f, 1f); if (Math.Abs(v - _done) > 0.0005f) { _done = v; Invalidate(); } }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float r = Height / 2f;
        using (var track = new SolidBrush(Color.FromArgb(50, 255, 255, 255)))
        using (var all = Rounded(new RectangleF(0, 0, Width - 1, Height - 1), r)) g.FillPath(track, all);
        float w = Math.Max(Height, (Width - 1) * _done);
        if (_done <= 0f) return;
        using var fill = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), Theme.Pink, Theme.Orange, 0f);
        using var part = Rounded(new RectangleF(0, 0, w, Height - 1), r);
        g.FillPath(fill, part);
    }

    private static GraphicsPath Rounded(RectangleF b, float r)
    {
        var p = new GraphicsPath();
        float d = Math.Min(r * 2, Math.Min(b.Width, b.Height));
        p.AddArc(b.X, b.Y, d, d, 180, 90);
        p.AddArc(b.Right - d, b.Y, d, d, 270, 90);
        p.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
        p.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>
/// The BRA VIce logo, drawn (no image file): a retro Leonida sunset over the sea with palms and a
/// neon grid, and the "BRA VIce" wordmark in the sunset gradient. Scales with its size.
/// </summary>
internal sealed class BraViceLogo : Control
{
    public BraViceLogo()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float w = Width - 1, h = Height - 1;
        if (w < 40 || h < 40) return;
        float u = Math.Min(w, h) / 300f;
        using var frame = Theme.Round(new RectangleF(0, 0, w, h), 22 * u);

        // Sky: night purple into pink into orange at the horizon.
        float horizon = h * 0.58f;
        using (var sky = new LinearGradientBrush(new RectangleF(0, 0, w, horizon + 1), Color.Black, Color.White, 90f))
        {
            sky.InterpolationColors = new ColorBlend(3)
            {
                Colors = [Color.FromArgb(34, 12, 70), Color.FromArgb(178, 44, 140), Color.FromArgb(255, 132, 72)],
                Positions = [0f, 0.62f, 1f],
            };
            g.SetClip(frame);
            g.FillRectangle(sky, 0, 0, w + 1, horizon + 1);
        }
        // Sea / ground below the horizon.
        using (var sea = new LinearGradientBrush(new RectangleF(0, horizon, w, h - horizon + 1), Color.FromArgb(40, 10, 60), Color.FromArgb(12, 6, 24), 90f))
            g.FillRectangle(sea, 0, horizon, w + 1, h - horizon + 1);

        // The sun with its retro bands cut out.
        float sr = w * 0.27f, sx = w / 2f, sy = horizon - sr * 0.15f;
        var sunRect = new RectangleF(sx - sr, sy - sr, sr * 2, sr * 2);
        using (var sun = new LinearGradientBrush(sunRect, Color.FromArgb(255, 236, 120), Color.FromArgb(255, 64, 150), 90f))
        {
            var state = g.Save();
            using var sunClip = new GraphicsPath();
            sunClip.AddRectangle(new RectangleF(0, 0, w + 1, horizon));
            g.SetClip(sunClip, CombineMode.Intersect);
            for (int i = 0; i < 5; i++)
            {
                float y = horizon - sr * (0.66f - i * 0.13f);
                g.ExcludeClip(Rectangle.Round(new RectangleF(0, y, w + 1, Math.Max(1f, sr * (0.025f + i * 0.02f)))));
            }
            g.FillEllipse(sun, sunRect);
            g.Restore(state);
            g.SetClip(frame);
        }

        // Neon grid on the ground, in perspective.
        using (var grid = new Pen(Color.FromArgb(150, 255, 64, 170), Math.Max(1f, 1.4f * u)))
        {
            for (int i = 1; i <= 6; i++)
            {
                float t = i / 6f, y = horizon + (h - horizon) * t * t;
                g.DrawLine(grid, 0, y, w, y);
            }
            for (int i = -6; i <= 6; i++)
                g.DrawLine(grid, sx + i * w * 0.035f, horizon, sx + i * w * 0.28f, h);
        }
        using (var line = new Pen(Color.FromArgb(230, 255, 190, 120), Math.Max(1f, 2f * u)))
            g.DrawLine(line, 0, horizon, w, horizon);

        // Palms, black against the sunset.
        Palm(g, w * 0.13f, horizon + 6 * u, h * 0.50f, -1, u);
        Palm(g, w * 0.87f, horizon + 6 * u, h * 0.42f, 1, u);
        Palm(g, w * 0.95f, horizon + 4 * u, h * 0.30f, 1, u);

        // Wordmark: BRA above, VIce big in the sunset gradient, with a dark shadow.
        float top = h * 0.565f;
        using (var small = new Font("Segoe UI Black", 15f * u, FontStyle.Italic, GraphicsUnit.Pixel))
        using (var white = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
        {
            var fmt = new StringFormat { Alignment = StringAlignment.Center };
            g.DrawString("B  R  A", small, white, new RectangleF(0, top, w, 24 * u), fmt);
        }
        using (var path = new GraphicsPath())
        {
            var fmt = new StringFormat { Alignment = StringAlignment.Center };
            path.AddString("VIce", new FontFamily("Segoe UI Black"), (int)FontStyle.Italic, 68f * u, new RectangleF(0, top + 14 * u, w, 90 * u), fmt);
            using (var shadow = (GraphicsPath)path.Clone())
            {
                using var move = new Matrix();
                move.Translate(3 * u, 4 * u);
                shadow.Transform(move);
                using var dark = new SolidBrush(Color.FromArgb(200, 20, 6, 40));
                g.FillPath(dark, shadow);
            }
            var b = path.GetBounds();
            using var fill = new LinearGradientBrush(new RectangleF(b.X, b.Y, Math.Max(1, b.Width), Math.Max(1, b.Height)), Color.Black, Color.White, 0f);
            fill.InterpolationColors = new ColorBlend(3)
            {
                Colors = [Color.FromArgb(255, 70, 160), Color.FromArgb(255, 150, 70), Color.FromArgb(255, 220, 110)],
                Positions = [0f, 0.6f, 1f],
            };
            g.FillPath(fill, path);
            using var edge = new Pen(Color.FromArgb(240, 255, 255, 255), Math.Max(1f, 1.6f * u));
            g.DrawPath(edge, path);
        }
        using (var tag = new Font("Segoe UI", 10f * u, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var muted = new SolidBrush(Color.FromArgb(220, 255, 200, 230)))
        {
            var fmt = new StringFormat { Alignment = StringAlignment.Center };
            g.DrawString("LEONIDA  ·  GTA VI NO PC  ·  MATPORT", tag, muted, new RectangleF(0, h - 20 * u, w, 16 * u), fmt);
        }
        g.ResetClip();
        using var border = new Pen(Color.FromArgb(120, 255, 120, 200), Math.Max(1f, 1.5f * u));
        g.DrawPath(border, frame);
    }

    /// <summary>A palm: a leaning trunk and a crown of leaves, filled black.</summary>
    private static void Palm(Graphics g, float x, float ground, float height, int lean, float u)
    {
        using var black = new SolidBrush(Color.FromArgb(235, 14, 4, 24));
        float topX = x + lean * height * 0.18f, topY = ground - height;
        using (var trunk = new GraphicsPath())
        {
            float wb = 7 * u, wt = 3 * u;
            trunk.AddBezier(x - wb, ground, x + lean * height * 0.02f - wb, ground - height * 0.5f, topX - wt * 2, topY + height * 0.2f, topX - wt, topY);
            trunk.AddLine(topX - wt, topY, topX + wt, topY);
            trunk.AddBezier(topX + wt, topY, topX + wt * 2, topY + height * 0.2f, x + lean * height * 0.02f + wb, ground - height * 0.5f, x + wb, ground);
            trunk.CloseFigure();
            g.FillPath(black, trunk);
        }
        float len = height * 0.42f;
        foreach (var a in new[] { -170f, -140f, -105f, -75f, -40f, -10f, 20f, 160f })
        {
            double r = a * Math.PI / 180;
            var tip = new PointF(topX + (float)Math.Cos(r) * len, topY + (float)Math.Sin(r) * len * 0.55f + len * 0.35f);
            var mid = new PointF(topX + (float)Math.Cos(r) * len * 0.5f, topY + (float)Math.Sin(r) * len * 0.5f - len * 0.08f);
            using var leaf = new GraphicsPath();
            float t = 5 * u;
            leaf.AddBezier(topX, topY, mid.X, mid.Y - t, mid.X, mid.Y - t, tip.X, tip.Y);
            leaf.AddBezier(tip.X, tip.Y, mid.X, mid.Y + t, mid.X, mid.Y + t, topX, topY);
            g.FillPath(black, leaf);
        }
    }
}

/// <summary>Hero title: displays the official GTA VI logo image when set, or clean Poppins bold text.</summary>
internal sealed class SunsetTitle : Control
{
    private Image? _logo;
    public Image? LogoImage { get => _logo; set { _logo = value; Invalidate(); } }

    public SunsetTitle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = Theme.Display(36f);
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        if (_logo != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Min((float)Width / _logo.Width, (float)Height / _logo.Height);
            float w = _logo.Width * scale, h = _logo.Height * scale;
            g.DrawImage(_logo, 0, (Height - h) / 2f, w, h);
            return;
        }
        using var brush = new SolidBrush(Theme.Text);
        using var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Text, Font, brush, new RectangleF(0, 0, Width, Height), fmt);
    }
}

/// <summary>A clean borderless rounded button with smooth hover and press.</summary>
internal sealed class PillButton : Control, IAnimated
{
    private bool _hover, _down;
    private float _h, _p;
    public Color Fill { get; set; } = Color.FromArgb(255, 24, 28, 38);
    public Color? FillTo { get; set; }
    public Color Ink { get; set; } = Theme.Text;
    public float Radius { get; set; } = 12;
    public string Icon { get; set; } = "";
    public bool Active { get; set; }
    public bool Static { get; set; }
    public bool IsTab { get; set; }
    public Image? ImageIcon { get; set; }
    /// <summary>A drawn icon (into the square given, in the ink) in place of <see cref="Icon"/>'s glyph.</summary>
    public Action<Graphics, RectangleF, Color>? DrawIcon { get; set; }

    public PillButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = Theme.Ui(9.5f, FontStyle.Bold);
        Size = new Size(150, 42);
    }

    private void Wake() { if (!Static) Anim.Run(this); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Wake(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Wake(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Wake(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Wake(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    public bool Step(float dt)
    {
        if (IsDisposed) return false;
        float th = _hover ? 1f : 0f, tp = _down ? 1f : 0f;
        _h = Anim.Toward(_h, th, 14f, dt);
        _p = Anim.Toward(_p, tp, 22f, dt);
        Invalidate();
        return _h != th || _p != tp;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float inset = _p * 1.2f;
        var r = new RectangleF(inset, inset, Width - 2 * inset - 1, Height - 2 * inset - 1);
        using var path = Theme.Round(r, Radius);
        bool primary = FillTo != null;
        float lit = Active ? 1f : _h;
        if (IsTab)
        {
            if (Active || _h > 0.01f)
            {
                var bg = Active ? Color.FromArgb(172, 20, 25, 38) : Color.FromArgb((int)(128 * _h), 20, 25, 38);
                using var tb = new SolidBrush(bg);
                g.FillPath(tb, path);
            }
        }
        else
        {
            bool glassFill = !primary && Fill.A < 255;
            Color a = Enabled ? Fill : Color.FromArgb(glassFill ? 120 : 255, 22, 25, 33);
            Color b = Enabled ? FillTo ?? Fill : a;
            if (Enabled)
            {
                if (primary)
                {
                    a = Theme.Lerp(a, Color.White, 0.12f * _h);
                    b = Theme.Lerp(b, Color.White, 0.12f * _h);
                }
                else if (glassFill)
                {
                    Color hoverTarget = Active ? Color.FromArgb(212, 48, 56, 82) : Color.FromArgb(196, 40, 48, 70);
                    a = Theme.Lerp(a, hoverTarget, _h * 0.85f);
                    b = a;
                }
                else
                {
                    a = Theme.Lerp(a, Active ? Color.FromArgb(255, 40, 46, 64) : Theme.CardHover, lit);
                    b = a;
                }
            }
            if (a.A > 0 || b.A > 0)
            {
                using var brush = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), a, b, LinearGradientMode.Horizontal);
                g.FillPath(brush, path);
            }
        }
        var ink = Enabled ? Ink : Theme.Muted;
        if (ImageIcon != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var plain = StringFormat.GenericTypographic;
            float side = Font.GetHeight(g) * 1.05f, textW = g.MeasureString(Text, Font, PointF.Empty, plain).Width;
            float space = 9f, left = r.X + Math.Max(8, (r.Width - side - space - textW) / 2);
            g.DrawImage(ImageIcon, new RectangleF(left, r.Y + (r.Height - side) / 2, side, side));
            using var textBrush = new SolidBrush(ink);
            using var middle = new StringFormat(plain) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(Text, Font, textBrush, new RectangleF(left + side + space, r.Y, Math.Max(1, r.Right - (left + side + space) - 4), r.Height), middle);
            return;
        }
        if (DrawIcon != null)
        {
            if (string.IsNullOrEmpty(Text))
            {
                float s = MathF.Min(r.Width, r.Height) * 0.44f;
                DrawIcon(g, new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s), ink);
                return;
            }
            var plain = StringFormat.GenericTypographic;
            float side = Font.GetHeight(g) * 1.05f, textW = g.MeasureString(Text, Font, PointF.Empty, plain).Width;
            float space = 9f, left = r.X + Math.Max(8, (r.Width - side - space - textW) / 2);
            DrawIcon(g, new RectangleF(left, r.Y + (r.Height - side) / 2, side, side), ink);
            using var textBrush = new SolidBrush(ink);
            using var middle = new StringFormat(plain) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(Text, Font, textBrush, new RectangleF(left + side + space, r.Y, Math.Max(1, r.Right - (left + side + space) - 4), r.Height), middle);
            return;
        }
        if (string.IsNullOrEmpty(Icon)) { Theme.Centre(g, Text, Font, ink, r); return; }
        // The icon in Segoe UI Symbol (Segoe UI has no such glyphs), then the text, centred together.
        using var symbol = new Font("Segoe UI Symbol", Font.Size + 1f, FontStyle.Regular);
        if (string.IsNullOrEmpty(Text)) { Theme.Centre(g, Icon, symbol, ink, r); return; }
        var typo = StringFormat.GenericTypographic;
        float iw = g.MeasureString(Icon, symbol, PointF.Empty, typo).Width, tw = g.MeasureString(Text, Font, PointF.Empty, typo).Width;
        float gap = Font.Size * 0.8f, x = r.X + Math.Max(4, (r.Width - iw - gap - tw) / 2);
        using var inkBrush = new SolidBrush(ink);
        using var mid = new StringFormat(typo) { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Icon, symbol, inkBrush, new RectangleF(x, r.Y, iw + 4, r.Height), mid);
        g.DrawString(Text, Font, inkBrush, new RectangleF(x + iw + gap, r.Y, Math.Max(1, r.Right - (x + iw + gap) - 4), r.Height), mid);
    }
}

/// <summary>
/// GitHub's mark (the Octocat in a circle), drawn from its 16-unit outline: a small reader of the
/// path commands it uses (M C c Z, and its one arc, part of the circle round 8,8).
/// </summary>
internal static class GitHubMark
{
    private const string Outline =
        "M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27.68 0 1.36.09 2 .27 1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95.29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.013 8.013 0 0 0 16 8c0-4.42-3.58-8-8-8z";

    private static GraphicsPath? _path;

    public static void Draw(Graphics g, RectangleF into, Color ink)
    {
        _path ??= Parse();
        var state = g.Save();
        g.TranslateTransform(into.X, into.Y);
        g.ScaleTransform(into.Width / 16f, into.Height / 16f);
        using var brush = new SolidBrush(ink);
        g.FillPath(brush, _path);
        g.Restore(state);
    }

    private static GraphicsPath Parse()
    {
        var path = new GraphicsPath(FillMode.Alternate);
        var tokens = System.Text.RegularExpressions.Regex.Matches(Outline, @"[MCcAZz]|-?(?:\d+\.\d*|\.\d+|\d+)").Select(m => m.Value).ToList();
        int i = 0;
        char cmd = 'M';
        PointF at = PointF.Empty, start = PointF.Empty;
        float Num() => float.Parse(tokens[i++], System.Globalization.CultureInfo.InvariantCulture);
        while (i < tokens.Count)
        {
            if (char.IsLetter(tokens[i][0])) cmd = tokens[i++][0];
            switch (cmd)
            {
                case 'M':
                    at = start = new PointF(Num(), Num());
                    path.StartFigure();
                    cmd = 'L';
                    break;
                case 'L':
                    { var to = new PointF(Num(), Num()); path.AddLine(at, to); at = to; }
                    break;
                case 'C':
                    { var a = new PointF(Num(), Num()); var b = new PointF(Num(), Num()); var to = new PointF(Num(), Num()); path.AddBezier(at, a, b, to); at = to; }
                    break;
                case 'c':
                    {
                        var a = new PointF(at.X + Num(), at.Y + Num()); var b = new PointF(at.X + Num(), at.Y + Num()); var to = new PointF(at.X + Num(), at.Y + Num());
                        path.AddBezier(at, a, b, to); at = to;
                    }
                    break;
                case 'A':
                    {
                        Num(); Num(); Num(); Num(); Num(); // radii, turn, flags: the circle round 8,8, the short way back
                        var to = new PointF(Num(), Num());
                        float a0 = (float)(Math.Atan2(at.Y - 8, at.X - 8) * 180 / Math.PI), a1 = (float)(Math.Atan2(to.Y - 8, to.X - 8) * 180 / Math.PI);
                        float sweep = a1 - a0;
                        if (sweep > 180) sweep -= 360;
                        if (sweep < -180) sweep += 360;
                        path.AddArc(0, 0, 16, 16, a0, sweep);
                        at = to;
                    }
                    break;
                case 'Z':
                case 'z':
                    path.CloseFigure();
                    at = start;
                    break;
                default:
                    i++;
                    break;
            }
        }
        return path;
    }
}

/// <summary>A switch whose knob glides; with a label.</summary>
internal sealed class Toggle : Control, IAnimated
{
    private bool _on;
    private float _k;
    public event EventHandler? Changed;

    public bool On
    {
        get => _on;
        set { if (_on != value) { _on = value; Anim.Run(this); } }
    }

    public Toggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = Theme.Ui(10f);
        Size = new Size(280, 30);
    }

    public bool Step(float dt)
    {
        if (IsDisposed) return false;
        float t = _on ? 1f : 0f;
        _k = Anim.Toward(_k, t, 6f, dt);
        Invalidate();
        return _k != t;
    }

    protected override void OnClick(EventArgs e) { On = !On; Changed?.Invoke(this, EventArgs.Empty); base.OnClick(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float k = Anim.Ease(_k);
        var track = new RectangleF(1, (Height - 20) / 2f, 40, 20);
        using (var path = Theme.Round(track, 10))
        using (var brush = new SolidBrush(Theme.Lerp(Color.FromArgb(255, 34, 38, 52), Theme.Pink, k)))
            g.FillPath(brush, path);
        float knob = track.X + 3 + k * (track.Width - 20);
        using (var white = new SolidBrush(Color.White)) g.FillEllipse(white, knob, track.Y + 3, 14, 14);
        using var brushText = new SolidBrush(Enabled ? Theme.Text : Theme.Muted);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Text, Font, brushText, new RectangleF(50, 0, Width - 50, Height), format);
    }
}

/// <summary>A game in the library grid: its cover (or a gradient with its initials) and its name.</summary>
internal sealed class GameCard : Control, IAnimated
{
    private bool _hover;
    private float _h;
    private readonly Image? _cover;
    public GameEntry Game { get; }
    public bool Picked { get; set; }

    public GameCard(GameEntry game)
    {
        Game = game;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Ink;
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
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Anim.Run(this); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Anim.Run(this); base.OnMouseLeave(e); }

    public bool Step(float dt)
    {
        if (IsDisposed) return false;
        float t = _hover ? 1f : 0f;
        _h = Anim.Toward(_h, t, 6f, dt);
        Invalidate();
        return _h != t;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float lift = 5 * (1 - Anim.Ease(_h));
        var art = new RectangleF(2, 2 + lift, Width - 4, Height - 56);
        using (var path = Theme.Round(art, 14))
        {
            g.SetClip(path);
#if LEGACY_MAINFORM
            if (_cover != null) Stage.Cover(g, _cover, art);
            else
#endif
            {
                using var brush = new LinearGradientBrush(art, Theme.FromName(Game.Name), Theme.Back, 60f);
                g.FillRectangle(brush, art);
                using var big = Theme.Display(34f);
                Theme.Centre(g, Theme.Initials(Game.Name), big, Color.FromArgb(230, 255, 255, 255), art);
            }
            g.ResetClip();
            if (Game.Favorite)
            {
#if LEGACY_MAINFORM
                TablerIcons.Draw(g, "star", new RectangleF(art.Right - 30, art.Y + 10, 18, 18), Theme.Orange);
#endif
            }
        }
        using var nameFont = Theme.Ui(10.5f, FontStyle.Bold);
        TextRenderer.DrawText(g, Game.Name, nameFont, new Rectangle(2, Height - 48, Width - 4, 22), Theme.Text, Theme.Ink, TextFormatFlags.EndEllipsis);
        using var small = Theme.Ui(8.5f);
        var when = Game.LastPlayedUtc.HasValue ? Game.LastPlayedUtc.Value.ToLocalTime().ToString("dd/MM") : "";
        TextRenderer.DrawText(g, Game.LaunchCount > 0 ? $"{Game.LaunchCount}× · {when}" : "—", small, new Rectangle(2, Height - 26, Width - 4, 20), Theme.Muted, Theme.Ink, TextFormatFlags.EndEllipsis);
    }
}

#if LEGACY_MAINFORM
/// <summary>A game in the icon rail: its cover or initials in a rounded square.</summary>
internal sealed class RailButton : Control, IAnimated
{
    private bool _hover;
    private float _h;
    private readonly Image? _cover;
    public string Initials { get; set; } = "";
    public bool Picked { get; set; }
    public string Badge { get; set; } = "";
    public Action<Graphics, RectangleF, Color>? DrawIcon { get; set; }

    public RailButton(Image? cover = null)
    {
        _cover = cover;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(52, 48);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Anim.Run(this); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Anim.Run(this); base.OnMouseLeave(e); }
    protected override void Dispose(bool disposing) { if (disposing) _cover?.Dispose(); base.Dispose(disposing); }

    public bool Step(float dt)
    {
        if (IsDisposed) return false;
        float t = _hover ? 1f : 0f;
        _h = Anim.Toward(_h, t, 7f, dt);
        Invalidate();
        return _h != t;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(2, 2, Width - 4, Height - 4);
        using var path = Theme.Round(r, 12);
        using (var fill = new SolidBrush(Picked ? Color.FromArgb(255, 32, 37, 50) : Theme.Lerp(Color.FromArgb(0, Theme.Card), Theme.Card, _h)))
            g.FillPath(fill, path);
        if (DrawIcon != null)
        {
            float s = 20f;
            DrawIcon(g, new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s), Picked || _h > 0.5f ? Theme.Text : Theme.Muted);
        }
        else if (_cover != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var inner = RectangleF.Inflate(r, -7, -7);
            float scale = Math.Min(inner.Width / _cover.Width, inner.Height / _cover.Height);
            float w = _cover.Width * scale, h = _cover.Height * scale;
            g.DrawImage(_cover, inner.X + (inner.Width - w) / 2f, inner.Y + (inner.Height - h) / 2f, w, h);
        }
        else
        {
            using var f = Theme.Ui(Initials.Length > 1 ? 11.5f : 16f, FontStyle.Bold);
            Theme.Centre(g, Initials, f, Picked || _h > 0.5f ? Theme.Text : Theme.Muted, r);
        }
    }
}

#endif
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

    private static double? _vramGb;

    /// <summary>The largest card's own memory in GB, from the display driver's registry entry (0: not found).</summary>
    public static double VramGb
    {
        get
        {
            if (_vramGb is { } known) return known;
            long most = 0;
            try
            {
                using var display = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                foreach (var sub in display?.GetSubKeyNames() ?? [])
                {
                    if (!sub.All(char.IsDigit)) continue;
                    using var key = display!.OpenSubKey(sub);
                    long bytes = key?.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long q => q,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        _ => key?.GetValue("HardwareInformation.MemorySize") switch
                        {
                            int d => (uint)d,
                            byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0),
                            _ => 0,
                        },
                    };
                    most = Math.Max(most, bytes);
                }
            }
            catch { }
            _vramGb = most / (1024.0 * 1024 * 1024);
            return _vramGb.Value;
        }
    }

    /// <summary>A card of under 10 GB (8 GB and the like): the logs of 2026-12-01 ran out of its memory with High textures.</summary>
    public static bool SmallCard => VramGb > 0 && VramGb < 10;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>The PC's RAM and its commit limit (RAM and page files together), in GB; zeros if unknown.</summary>
    public static (double Ram, double Commit) Memory()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref s)) return (0, 0);
        const double gb = 1024.0 * 1024 * 1024;
        return (s.TotalPhys / gb, s.TotalPageFile / gb);
    }

    /// <summary>
    /// The commit limit under which the game runs out of memory. The title alone asks for about 36 GB
    /// (two 16 GB ranges and 3.8 GB more, every run's log), and the layer's copies come on top: a PC
    /// with 24 GB of RAM and a small page file stopped a minute into the world with "memory allocation
    /// of 6291456 bytes failed" (3.4 GB of commit left, 7.8 GB of RAM still free; 2026-12-01, RX 7600).
    /// The development PC runs with 96 GB (32 GB of RAM and 64 GB of page files).
    /// </summary>
    public const double CommitNeededGb = 56, CommitAdvisedGb = 64;

    /// <summary>Whether the start goes on: with too small a commit limit, the player is told how to grow
    /// the page file and asked; once a session.</summary>
    public static bool MemoryOk(IWin32Window owner, Func<string, string, string> t)
    {
        var (ram, commit) = Memory();
        if (commit <= 0 || commit >= CommitNeededGb || _memoryAsked) return true;
        _memoryAsked = true;
        double page = Math.Ceiling(Math.Max(CommitAdvisedGb - ram, 16));
        return MessageBox.Show(owner, t(
                $"Pouca memória virtual: {ram:0} GB de RAM + arquivo de paginação = {commit:0} GB.\n\n" +
                $"O jogo precisa de cerca de {CommitNeededGb:0} GB (recomendado {CommitAdvisedGb:0} GB). Com menos, ele fecha ao entrar no mundo com \"memory allocation ... failed\".\n\n" +
                "Como aumentar (uma vez só):\n" +
                "1. Tecla Windows → digite \"Exibir configurações avançadas do sistema\" e abra.\n" +
                "2. Desempenho → Configurações → aba Avançado → Memória virtual → Alterar.\n" +
                "3. Desmarque \"Gerenciar automaticamente\", escolha um SSD com espaço livre, marque \"Tamanho personalizado\".\n" +
                $"4. Tamanho inicial e máximo: {page * 1024:0} MB ({page:0} GB). Clique em Definir, OK, e reinicie o PC.\n\n" +
                "Abrir o jogo mesmo assim?",
                $"Not enough virtual memory: {ram:0} GB of RAM + page file = {commit:0} GB.\n\n" +
                $"The game needs about {CommitNeededGb:0} GB ({CommitAdvisedGb:0} GB advised). With less, it closes on entering the world with \"memory allocation ... failed\".\n\n" +
                "How to grow it (once):\n" +
                "1. Windows key → type \"View advanced system settings\" and open it.\n" +
                "2. Performance → Settings → Advanced tab → Virtual memory → Change.\n" +
                "3. Untick \"Automatically manage\", pick an SSD with free space, tick \"Custom size\".\n" +
                $"4. Initial and maximum size: {page * 1024:0} MB ({page:0} GB). Click Set, OK, and restart the PC.\n\n" +
                "Open the game anyway?"),
            "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private static bool _memoryAsked;

    /// AMD and Intel: the upscale row is AMD FSR 4/3.1 (BRAVICE_FSR_PC) and frame generation is FSR 3, 2x.
    public static bool FsrInstead => !DlssPossible;

    /// Upscaling and frame generation can be chosen: DLSS on NVIDIA, AMD FSR elsewhere.
    public static bool UpscalePossible => true;
}


/// <summary>
/// The project's Pix (Brazil's instant payments): a static BR Code for a random key, no amount,
/// so whoever scans it picks the value. EMV fields, then CRC16-CCITT (0x1021, from 0xFFFF).
/// </summary>
internal static class Pix
{
    public const string Key = "4f1a7875-34b0-4164-bbb6-6e131071a20d";
    public const string Name = "MATHEUS SOARES DE MELO";
    public const string City = "BRASIL";

    private static string Field(string id, string value) => id + value.Length.ToString("D2") + value;

    public static string Payload
    {
        get
        {
            var account = Field("00", "br.gov.bcb.pix") + Field("01", Key);
            var body = Field("00", "01") + Field("26", account) + Field("52", "0000") + Field("53", "986") + Field("58", "BR")
                       + Field("59", Name) + Field("60", City) + Field("62", Field("05", "***")) + "6304";
            return body + Crc16(body).ToString("X4");
        }
    }

    private static ushort Crc16(string text)
    {
        ushort crc = 0xFFFF;
        foreach (byte b in System.Text.Encoding.UTF8.GetBytes(text))
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    /// <summary>The QR code of <see cref="Payload"/>, black on white; null if it cannot be made.</summary>
    public static Image? Qr()
    {
        try
        {
            using var generator = new QRCoder.QRCodeGenerator();
            using var data = generator.CreateQrCode(Payload, QRCoder.QRCodeGenerator.ECCLevel.M);
            var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
            using var ms = new MemoryStream(png);
            using var image = Image.FromStream(ms);
            return new Bitmap(image);
        }
        catch { return null; }
    }
}

/// <summary>One option row: wraps either a GlideSelect dropdown or a SquishSwitch toggle.</summary>
// The old WinForms window (Program opens WebLauncherForm): its controls (GlideSelect, SquishSwitch,
// AuroraRenderer, ...) are not in this tree, so it is left out of the build.
#if LEGACY_MAINFORM
internal sealed class OptionRow
{
    public string[] Keys = [];
    public Control Input { get; set; } = null!;
    public GlideSelect? SelectBox { get; set; }
    public SquishSwitch? SwitchBox { get; set; }
    public string OnValue { get; set; } = "on";
    public string OffValue { get; set; } = "off";
    public (string Text, string Value)[] Choices = [];
    public event EventHandler? ValueChanged;

    public bool Enabled
    {
        get => Input.Enabled;
        set => Input.Enabled = value;
    }

    public string? Value =>
        SwitchBox != null
            ? (SwitchBox.On ? OnValue : OffValue)
            : SelectBox?.SelectedValue;

    public void Select(string? value)
    {
        if (SwitchBox != null)
        {
            SwitchBox.On = string.Equals(value, OnValue, StringComparison.OrdinalIgnoreCase);
            return;
        }
        SelectBox?.SelectValue(value);
    }

    public void WireEvents()
    {
        if (SelectBox != null) SelectBox.SelectedIndexChanged += (s, e) => ValueChanged?.Invoke(this, e);
        if (SwitchBox != null) SwitchBox.Changed += (s, e) => ValueChanged?.Invoke(this, e);
    }
}

public sealed class MainForm : Form
{
    private const string Version = "v4.0.0";
    private const string ReleasesUrl = "https://github.com/0moonknight/BRAVIce_Nvidia_AMD/releases";
    private const string ProjectUrl = "https://github.com/0moonknight/BRAVIce_Nvidia_AMD";
    private const string LatestReleaseApi = "https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/latest";
    /// <summary>A port folder's files an update never replaces: the player's own settings and records.</summary>
    private static readonly string[] KeptOnUpdate = ["bravice-settings.txt", "game-path.txt", "launch-last.txt", "bravice.toml"];

    /// <summary>The port's version: its runtime-tag.txt (a release writes it), else this build's.</summary>
    private string InstalledVersion()
    {
        try
        {
            if (FindRepositoryRoot() is { } root && File.Exists(Path.Combine(root, "runtime-tag.txt")))
            {
                var tag = File.ReadAllText(Path.Combine(root, "runtime-tag.txt")).Trim();
                if (tag.Length is > 0 and < 40) return tag;
            }
        }
        catch (Exception) { }
        return Version;
    }

    /// <summary>Whether the port folder's version (runtime-tag.txt, "v3.6.1") is older than the launcher's;
    /// false where either does not read as a version (latest-build, a test tag).</summary>
    internal static bool PortOlderThanLauncher(string port, string launcher)
    {
        static Version? Parse(string v)
        {
            var m = Regex.Match(v.Trim(), @"^v?(\d+)\.(\d+)\.(\d+)$");
            return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
        }
        return Parse(port) is { } p && Parse(launcher) is { } l && p < l;
    }

    private void ShowUpdate(float done, string text)
    {
        _update = (done, text);
        RefreshHome();
    }

    /// <summary>
    /// "Buscar atualizações": the latest release on GitHub, put in the port folder chosen before
    /// (asked for first when there is none). Its zip (else the source archive, with its bravice.exe)
    /// replaces the folder's files after a yes; the player's settings stay, and each file replaced
    /// is kept in backups\antes-atualizacao-&lt;tag&gt;. A folder named after a version is renamed to
    /// the new one. The status bar shows the download and the copy.
    /// </summary>
    private async Task UpdatePort()
    {
        if (_update != null) return;
        var root = FindRepositoryRoot();
        if (root == null)
        {
            MessageBox.Show(this, T("Selecione primeiro a pasta do port que será atualizada.", "First select the port folder to update."),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (!ChooseMatportRepository(quiet: false) || (root = FindRepositoryRoot()) == null) return;
        }
        if (_gameRunning)
        {
            MessageBox.Show(this, T("Feche o jogo antes de atualizar.", "Close the game before updating."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string temp = Path.Combine(Path.GetTempPath(), "bravice-update-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ShowUpdate(0f, T("BUSCANDO…", "CHECKING…"));
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BRA-VIce-launcher");
            using var doc = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync(LatestReleaseApi));
            var rel = doc.RootElement;
            string tag = rel.GetProperty("tag_name").GetString() ?? "";
            string title = rel.TryGetProperty("name", out var n) ? n.GetString() ?? tag : tag;
            var assets = rel.GetProperty("assets").EnumerateArray()
                .Select(a => (Name: a.GetProperty("name").GetString() ?? "", Url: a.GetProperty("browser_download_url").GetString() ?? "", Size: a.GetProperty("size").GetInt64()))
                .ToList();
            var zip = assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            var runtime = assets.FirstOrDefault(a => a.Name.Equals("bravice.exe", StringComparison.OrdinalIgnoreCase) || a.Name.Equals("victory.exe", StringComparison.OrdinalIgnoreCase));
            string current = InstalledVersion();
            _update = null;
            RefreshHome();
            if (MessageBox.Show(this, T(
                    $"Atualizar o port para {title}?\n\nVersão instalada: {current}\nPasta: {root}\n\nTEM CERTEZA? Os arquivos da pasta do port serão SUBSTITUÍDOS pelos da nova versão.\nSuas configurações (bravice-settings.txt, game-path.txt) são mantidas, e uma cópia de cada arquivo trocado fica em backups\\antes-atualizacao-{tag}.",
                    $"Update the port to {title}?\n\nInstalled version: {current}\nFolder: {root}\n\nARE YOU SURE? The port folder's files will be REPLACED by the new version's.\nYour settings (bravice-settings.txt, game-path.txt) are kept, and a copy of each replaced file goes to backups\\antes-atualizacao-{tag}."),
                    "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            Directory.CreateDirectory(temp);
            var zipFile = Path.Combine(temp, "port.zip");
            string zipUrl = zip.Url is { Length: > 0 } ? zip.Url : rel.GetProperty("zipball_url").GetString() ?? "";
            await Download(http, zipUrl, zipFile, zip.Size, 0f, 0.8f);
            // The release's own SHA-256, when it gives one.
            if (assets.FirstOrDefault(a => a.Name.Equals(zip.Name + ".sha256", StringComparison.OrdinalIgnoreCase)) is { Url.Length: > 0 } sum)
            {
                var want = (await http.GetStringAsync(sum.Url)).Trim().Split(' ', '\t')[0];
                await using var s = File.OpenRead(zipFile);
                var got = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(s));
                if (!got.Equals(want, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(T("o arquivo baixado não confere com o SHA-256 do release", "the download does not match the release's SHA-256"));
            }
            ShowUpdate(0.82f, T("EXTRAINDO…", "EXTRACTING…"));
            var unpacked = Path.Combine(temp, "x");
            await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(zipFile, unpacked));
            // The zip's one top folder (Matport-VI/, or the source archive's owner-repo-sha/).
            var from = unpacked;
            while (Directory.GetFiles(from).Length == 0 && Directory.GetDirectories(from) is [var only]) from = only;
            if (runtime.Url is { Length: > 0 } && !File.Exists(Path.Combine(from, "target", "release", "bravice.exe")))
            {
                Directory.CreateDirectory(Path.Combine(from, "target", "release"));
                await Download(http, runtime.Url, Path.Combine(from, "target", "release", "bravice.exe"), runtime.Size, 0.82f, 0.9f);
            }
            File.WriteAllText(Path.Combine(from, "runtime-tag.txt"), tag);

            // Copy over, keeping the player's files and a backup of each one replaced.
            var backup = Path.Combine(root, "backups", "antes-atualizacao-" + string.Concat(tag.Split(Path.GetInvalidFileNameChars())));
            var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
            int done = 0;
            await Task.Run(() =>
            {
                foreach (var file in files)
                {
                    var rel2 = Path.GetRelativePath(from, file);
                    var to = Path.Combine(root, rel2);
                    bool kept = KeptOnUpdate.Contains(rel2, StringComparer.OrdinalIgnoreCase) && File.Exists(to);
                    if (!kept)
                    {
                        if (File.Exists(to))
                        {
                            var b = Path.Combine(backup, rel2);
                            Directory.CreateDirectory(Path.GetDirectoryName(b)!);
                            File.Copy(to, b, true);
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.Copy(file, to, true);
                    }
                    int k = Interlocked.Increment(ref done);
                    if (k % 25 == 0) BeginInvoke(() => ShowUpdate(0.9f + 0.1f * k / files.Length, T($"COPIANDO {k}/{files.Length}", $"COPYING {k}/{files.Length}")));
                }
            });

            // The folder's name follows the version (…-3.3.1 → …-3.4.0), when it names one.
            string renamed = "";
            var name = Path.GetFileName(root.TrimEnd('\\'));
            var bare = tag.TrimStart('v', 'V');
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?[-_ ]v?)\d+\.\d+(\.\d+)?([-.][0-9A-Za-z.]+)?$");
            if (m.Success && Path.GetDirectoryName(root.TrimEnd('\\')) is { } parent)
            {
                var newName = m.Groups[1].Value + bare;
                var newRoot = Path.Combine(parent, newName);
                if (!newName.Equals(name, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(newRoot))
                {
                    try
                    {
                        Directory.Move(root, newRoot);
                        _settings.MatportRepositoryPath = newRoot;
                        Save();
                        renamed = newRoot;
                    }
                    catch (Exception) { /* a file in use (this launcher inside it): the name stays */ }
                }
            }
            _update = null;
            ApplyLanguage();
            RefreshHome();
            MessageBox.Show(this, T(
                    $"Port atualizado para {title}.{(renamed.Length > 0 ? $"\n\nA pasta agora se chama:\n{renamed}" : "")}\n\nOs arquivos antigos que foram trocados estão em backups\\antes-atualizacao-{tag}. No próximo JOGAR, os shaders novos são preparados enquanto o jogo abre.",
                    $"Port updated to {title}.{(renamed.Length > 0 ? $"\n\nThe folder is now:\n{renamed}" : "")}\n\nThe old files that were replaced are in backups\\antes-atualizacao-{tag}. On the next PLAY, the new shaders are prepared while the game opens."),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            _update = null;
            RefreshHome();
            MessageBox.Show(this, T($"Não foi possível atualizar: {e.Message}\n\nNada foi apagado; os arquivos já trocados têm cópia em backups.", $"Could not update: {e.Message}\n\nNothing was deleted; files already replaced have a copy in backups."),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { }
        }
    }

    /// <summary>Downloads `url` to `to`, showing it on the bar between `from` and `upto`.</summary>
    private async Task Download(System.Net.Http.HttpClient http, string url, string to, long size, float from, float upto)
    {
        using var response = await http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? size;
        await using var input = await response.Content.ReadAsStreamAsync();
        await using var output = File.Create(to);
        var buffer = new byte[1 << 16];
        long got = 0, shown = -1;
        int read;
        while ((read = await input.ReadAsync(buffer)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read));
            got += read;
            long pct = total > 0 ? got * 100 / total : 0;
            if (pct != shown)
            {
                shown = pct;
                ShowUpdate(from + (upto - from) * (total > 0 ? (float)got / total : 0f),
                    total > 0 ? T($"BAIXANDO {pct}%", $"DOWNLOADING {pct}%") : T($"BAIXANDO {got >> 20} MB", $"DOWNLOADING {got >> 20} MB"));
            }
        }
    }
    // Shaders the play script leaves out (BRAVICE_LEAVE_OUT): with only the heat haze left out, the
    // faces' mesh relocation runs and faces sit where they belong (a little slower).
    private const string HeatHazeOnly = "731a39171b568298";
    // Keys of bravice-settings.txt this launcher owns; every other line is kept as it is.
    private static readonly string[] Owned =
    [
        "BRAVICE_MENU_RES", "BRAVICE_MENU_FPS", "BRAVICE_TEXTURE_ROOM_PERCENT", "BRAVICE_LEVELS_ON_DEMAND",
        "BRAVICE_MNK", "BRAVICE_LEAVE_OUT", "BRAVICE_WATER_LIGHT",
        // Written from the game entry too, so that a restart from the F1 menu (which passes none of
        // them to the play script) starts as PLAY did; a change in F1 is taken back (AdoptMenuChoices).
        "BRAVICE_MENU_CONSOLE", "BRAVICE_MENU_DLSS", "BRAVICE_MENU_FRAMEGEN", "BRAVICE_MENU_FG_TYPE",
    ];

    private readonly LauncherSettings _settings = SettingsStore.Load();
    private GameEntry? _selected;
    private readonly Stage _stage = new() { Dock = DockStyle.Fill };
    private readonly PillButton _homeTab = new() { DrawIcon = TablerIcons.Icon("home"), IsTab = true, Size = new Size(116, 40), Radius = 11, Font = Theme.Ui(9.2f, FontStyle.Bold) };
    private readonly PillButton _settingsTopBtn = new() { Text = "", Size = new Size(42, 40), Radius = 11, Fill = Color.FromArgb(148, 20, 24, 36), DrawIcon = TablerIcons.Icon("settings") };
    private readonly GlideTabBar _settingsBar = new() { Visible = false };
    private readonly List<List<Control>> _pages = [[], [], [], [], [], []];
    private int _page;
    private int _lastSettingsPage = 1;
    private readonly GlassCard _langBox = new() { Radius = 11, LiquidGlass = true, Tint = Color.FromArgb(146, 12, 15, 24) };
    private readonly PillButton _langPt = new() { Text = "PT", Radius = 8, Size = new Size(46, 30), Font = Theme.Ui(8.5f, FontStyle.Bold) };
    private readonly PillButton _langEn = new() { Text = "EN", Radius = 8, Size = new Size(46, 30), Font = Theme.Ui(8.5f, FontStyle.Bold) };
    private readonly PillButton _gear = new() { Text = "", Size = new Size(48, 48), Radius = 12, Fill = Color.FromArgb(148, 20, 24, 36), DrawIcon = TablerIcons.Icon("settings") };
    private readonly PillButton _prev = new() { Icon = "‹", Text = "", Size = new Size(36, 36), Radius = 18 };
    private readonly PillButton _nextSlide = new() { Icon = "›", Text = "", Size = new Size(36, 36), Radius = 18 };
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 2000 };
    /// <summary>The console's lines four times a second (the script writes thousands while preparing).</summary>
    private readonly System.Windows.Forms.Timer _consoleTimer = new() { Interval = 250 };
    private bool _gameRunning;

    // Home (Liquid Glass + MorphSlider + bottom Aurora architecture)
    private static readonly Color GlassMuted = Color.FromArgb(196, 206, 224);
    private readonly GlassCard _homeCard = new() { TransparentSurface = true };
    private readonly Caption _kicker = new(8.5f, FontStyle.Bold, Theme.Pink) { Visible = false };
    private readonly SunsetTitle _title = new();
    private readonly PictureBox _xboxIcon = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
    private readonly Caption _platformTitle = new(12.5f, FontStyle.Bold, Theme.Text);
    private readonly Caption _subtitle = new(9.5f, FontStyle.Regular, Color.FromArgb(240, 244, 252));
    private readonly GlassCard _setupCard = new() { Radius = 18, LiquidGlass = true, Tint = Color.FromArgb(156, 11, 14, 23) };
    private readonly Caption _setupHeading = new(8.5f, FontStyle.Bold, GlassMuted);
    private readonly Caption _profileHint = new(8.5f, FontStyle.Regular, GlassMuted);
    private readonly PillButton _seriesX = new() { Size = new Size(200, 44), Radius = 11, Fill = Color.FromArgb(130, 22, 27, 42) };
    private readonly PillButton _seriesS = new() { Size = new Size(200, 44), Radius = 11, Fill = Color.FromArgb(130, 22, 27, 42) };
    private readonly PillButton _play = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Radius = 14, Size = new Size(256, 56), DrawIcon = TablerIcons.Icon("player-play") };
    private readonly PillButton _settingsBtn = new() { Size = new Size(236, 56), Radius = 14, Fill = Color.FromArgb(166, 15, 19, 31), DrawIcon = TablerIcons.Icon("adjustments") };
    private readonly SquishSwitch _modMenu = new() { Width = 440, Height = 32, TrackWidth = 48, TrackHeight = 26, TrackColor = Color.FromArgb(170, 32, 36, 50), TrackOnColor = Theme.Pink, ThumbColor = Color.FromArgb(255, 160, 168, 188), ThumbOnColor = Color.White };
    private readonly PillButton[] _steps = [new() { Static = true, Visible = false }, new() { Static = true, Visible = false }, new() { Static = true, Visible = false }];
    private readonly Caption _summary = new(9f, FontStyle.Regular, Color.FromArgb(228, 234, 246));
    // Right Column (all Liquid Glass): System Status (2x2) + Project & Shortcuts + Pix Support
    private readonly GlassCard _statusCard = new() { Radius = 18, LiquidGlass = true, Tint = Color.FromArgb(156, 11, 14, 23) };
    private readonly Caption _statusHeading = new(8.5f, FontStyle.Bold, GlassMuted);
    private readonly PrepBar _prepBar = new();
    private readonly GlassCard _projectCard = new() { Radius = 18, LiquidGlass = true, Tint = Color.FromArgb(156, 11, 14, 23) };
    private readonly Caption _projectHeading = new(8.5f, FontStyle.Bold, GlassMuted);
    private readonly Caption _projectNote = new(8.5f, FontStyle.Regular, GlassMuted);
    private readonly GlassCard _keysCard = new() { Radius = 18, Visible = false };
    private readonly Caption _keysHeading = new(8.5f, FontStyle.Bold, GlassMuted);
    private readonly Caption _keysBody = new(8.8f, FontStyle.Regular, Color.FromArgb(236, 241, 250));
    /// <summary>What the play script writes, as the console window showed it: on the home card while the
    /// game is being prepared or started, and after a failure until the next PLAY (or ✕).</summary>
    private readonly TextBox _cmd = new()
    {
        Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Vertical,
        BorderStyle = BorderStyle.None, BackColor = Theme.Back, ForeColor = Theme.Muted,
        Font = new Font("Consolas", 8.5f), Visible = false, TabStop = false,
    };
    private readonly Label _consoleClose = new()
    {
        Text = "✕", AutoSize = false, Size = new Size(22, 20), TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Theme.Muted, BackColor = Theme.Back, Cursor = Cursors.Hand, Visible = false,
    };
    /// <summary>Lines read from the script, not shown yet (they come on reader threads).</summary>
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _consoleNew = new();
    /// <summary>A failure is shown in the console: it stays after the script ended.</summary>
    private bool _consoleError;
    private static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[A-Za-z]", RegexOptions.Compiled);
    /// <summary>The background preparation's last reading ("made total"), while it runs.</summary>
    private (long Made, long Total)? _prep;
    private readonly Caption[] _statusKey = [new(8f, FontStyle.Regular, GlassMuted), new(8f, FontStyle.Regular, GlassMuted), new(8f, FontStyle.Regular, GlassMuted), new(8f, FontStyle.Regular, GlassMuted)];
    private readonly Caption[] _statusValue = [new(10f, FontStyle.Bold), new(10f, FontStyle.Bold), new(10f, FontStyle.Bold), new(10f, FontStyle.Bold)];
    private readonly PillButton _updates = new() { Size = new Size(154, 40), Radius = 11, Fill = Color.FromArgb(136, 24, 30, 46), DrawIcon = TablerIcons.Icon("download") };
    // Side-by-side with Updates: the project on GitHub, with Tabler Filled GitHub icon.
    private readonly PillButton _github = new() { Size = new Size(154, 40), Radius = 11, Fill = Color.FromArgb(136, 24, 30, 46), DrawIcon = TablerIcons.Icon("brand-github") };
    /// <summary>An update of the port under way: how far, and what the version slot says meanwhile.</summary>
    private (float Done, string Text)? _update;
    // "Ajude o projeto": the project's Pix QR code and its copy-and-paste code (Liquid Glass card).
    private readonly GlassCard _pixCard = new() { Radius = 18, LiquidGlass = true, Tint = Color.FromArgb(156, 11, 14, 23) };
    private readonly PictureBox _pixQr = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Caption _pixTitle = new(11f, FontStyle.Bold, Theme.Text);
    private readonly Caption _pixNote = new(8.5f, FontStyle.Regular, GlassMuted);
    private readonly PillButton _pixCopy = new() { Radius = 10, Fill = Color.FromArgb(142, 26, 32, 48), DrawIcon = TablerIcons.Icon("copy") };
    // The same card on the Help page.
    private readonly GlassCard _helpPix = new() { Radius = 16, SolidSurface = true };
    private readonly PictureBox _helpPixQr = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Caption _helpPixTitle = new(11f, FontStyle.Bold, Theme.Text);
    private readonly Caption _helpPixNote = new(8.5f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _helpPixCopy = new() { Radius = 10, Fill = Color.FromArgb(255, 31, 36, 49), DrawIcon = TablerIcons.Icon("copy") };

    // Performance and graphics (modern Settings Hub: SquishSwitch + GlideSelect + overlay scrollbars)
    private static readonly Color SettingsSurface = Color.FromArgb(255, 16, 18, 25);
    private readonly GlassCard _perfCard = new() { Radius = 18, SolidSurface = true, Tint = SettingsSurface };
    private readonly Caption _perfTitle = new(18f, FontStyle.Bold), _perfNote = new(9f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _perfList = new() { AutoScroll = false, BackColor = SettingsSurface };
    private readonly SmoothScrollPanel _perfScroll;
    private readonly PillButton _perfSave = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(154, 42), Radius = 12, DrawIcon = TablerIcons.Icon("device-floppy") };
    private readonly PillButton _warm = new() { Size = new Size(196, 42), Radius = 12, Fill = Color.FromArgb(255, 28, 32, 46), DrawIcon = TablerIcons.Icon("flame") };
    private readonly GlassCard _gfxCard = new() { Radius = 18, SolidSurface = true, Tint = SettingsSurface };
    private readonly Caption _gfxTitle = new(18f, FontStyle.Bold), _gfxNote = new(9f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _gfxList = new() { AutoScroll = false, BackColor = SettingsSurface };
    private readonly SmoothScrollPanel _gfxScroll;
    private readonly ActionTile[] _presets = [
        new() { IconName = "bolt", IconAccent = Theme.Pink },
        new() { IconName = "adjustments", IconAccent = Theme.Cyan },
        new() { IconName = "sparkles", IconAccent = Theme.Orange },
        new() { IconName = "star", IconAccent = Theme.Purple },
    ];
    private readonly PillButton _gfxSave = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(154, 42), Radius = 12, DrawIcon = TablerIcons.Icon("device-floppy") };
    private readonly List<OptionRow> _perf = [];
    private readonly List<OptionRow> _gfx = [];
    private OptionRow? _console, _res, _tex, _dlss, _fg, _fgType, _fps, _mnk, _faces, _water, _preload;
    /// The Series S picture in the resolution row (not a value of BRAVICE_MENU_RES), and the Series X choice kept meanwhile.
    private const string SeriesSRes = "series-s-1080";
    private string _xRes = "1440";

    /// On Series S the resolution row shows 1080p and cannot be changed; on Series X it is the Series X choice again.
    private void MatchResToConsole()
    {
        if (_res == null || _console == null) return;
        bool seriesS = _console.Value == "series-s";
        if (seriesS)
        {
            if (_res.Value is { } v && v != SeriesSRes) _xRes = v;
            _res.Select(SeriesSRes);
        }
        else
        {
            _res.Select(_xRes);
        }
        _res.Enabled = !seriesS;
    }

    // Library, tools, help (redesigned modern surfaces)
    private readonly GlassCard _libCard = new() { Radius = 18, SolidSurface = true, Tint = SettingsSurface };
    private readonly Caption _libTitle = new(18f, FontStyle.Bold), _libNote = new(9f, FontStyle.Regular, Theme.Muted);
    private readonly FlowLayoutPanel _grid = new() { AutoScroll = false, BackColor = SettingsSurface, Padding = new Padding(8) };
    private readonly SmoothScrollPanel _gridScroll;
    private readonly GlassCard _searchBox = new() { Radius = 12, SolidSurface = true, Tint = Color.FromArgb(255, 25, 29, 42) };
    private readonly TextBox _search = new() { BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(255, 25, 29, 42), ForeColor = Theme.Text, Font = Theme.Ui(9.5f) };
    private readonly PillButton _add = new() { Size = new Size(158, 40), Radius = 11, Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, DrawIcon = TablerIcons.Icon("circle-plus") };
    private readonly PillButton _favorite = new() { Size = new Size(128, 40), Radius = 11, Fill = Color.FromArgb(255, 26, 30, 44), DrawIcon = TablerIcons.Icon("star") };
    private readonly PillButton _remove = new() { Size = new Size(120, 40), Radius = 11, Fill = Color.FromArgb(255, 26, 30, 44), Ink = Theme.Red, DrawIcon = TablerIcons.Icon("trash") };
    private readonly PillButton _editGame = new() { Size = new Size(116, 40), Radius = 11, Fill = Color.FromArgb(255, 26, 30, 44), DrawIcon = TablerIcons.Icon("pencil") };

    private readonly GlassCard _toolsCard = new() { Radius = 18, SolidSurface = true, Tint = SettingsSurface };
    private readonly Caption _toolsTitle = new(18f, FontStyle.Bold), _toolsSub = new(9f, FontStyle.Regular, Theme.Muted);
    private readonly GlassCard _toolsInfoCard = new() { Radius = 14, SolidSurface = true, Tint = Color.FromArgb(255, 24, 28, 39) };
    private readonly Caption _toolsNote = new(8.6f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _toolsList = new() { AutoScroll = false, BackColor = SettingsSurface };
    private readonly SmoothScrollPanel _toolsScroll;
    private readonly List<ActionTile> _toolTiles = [];

    private readonly GlassCard _helpCard = new() { Radius = 18, SolidSurface = true, Tint = SettingsSurface };
    private readonly Caption _helpTitle = new(18f, FontStyle.Bold), _helpSub = new(9f, FontStyle.Regular, Theme.Muted);
    private readonly GlassCard _helpGuideCard = new() { Radius = 16, SolidSurface = true, Tint = Color.FromArgb(255, 24, 28, 39) };
    private readonly Caption _helpNote = new(9.2f, FontStyle.Regular, Color.FromArgb(215, 222, 236));
    private readonly ActionTile _helpLogsTile = new() { IconName = "file-text", IconAccent = Theme.Cyan };
    private readonly ActionTile _helpGitHubTile = new() { IconName = "brand-github", IconAccent = Theme.Purple };

    private bool English => _settings.Language == "en";
    private string T(string pt, string en) => English ? en : pt;

    public MainForm()
    {
        _perfScroll = new SmoothScrollPanel(_perfList);
        _gfxScroll = new SmoothScrollPanel(_gfxList);
        _gridScroll = new SmoothScrollPanel(_grid);
        _toolsScroll = new SmoothScrollPanel(_toolsList);
        Text = "BRA VIce · Modern UI Preview";
        MinimumSize = new Size(1200, 760);
        Size = new Size(1360, 840);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Ui(10f);
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        _selected = _settings.Games.Where(g => g.IsMatport).OrderByDescending(g => g.LastPlayedUtc).FirstOrDefault()
                    ?? _settings.Games.OrderByDescending(g => g.LastPlayedUtc).FirstOrDefault();
        _stage.PortFolder = FindRepositoryRoot();
        Controls.Add(_stage);
        BuildFrame();
        BuildHome();
        BuildPerformance();
        BuildGraphics();
        BuildLibrary();
        BuildTools();
        BuildHelp();
        UsePipelinesFolder();
        _stage.OverlayPaint = PaintHomeHero;
        _stage.Resize += (_, _) => LayoutAll();
        _stage.AuroraTicked = fullFrame =>
        {
            if (_page != 0) return;
            if (fullFrame)
            {
                // Active horizontal Slide transition: repaint cards atomically (zero child-Caption HWND flicker!)
                _setupCard.Invalidate(false);
                _statusCard.Invalidate(false);
                _projectCard.Invalidate(false);
                _pixCard.Invalidate(false);
                _langBox.Invalidate(false);
                _play.Invalidate(false);
                _settingsBtn.Invalidate(false);
                _homeTab.Invalidate(false);
                _settingsTopBtn.Invalidate(false);
            }
            else
            {
                // Resting hold: seamless bottom Aurora flows across entire width -> repaint cards touching Aurora atomically!
                int auroraTop = _stage.Renderer.AuroraTopY;
                if (_setupCard.Visible && _setupCard.Bottom > auroraTop) _setupCard.Invalidate(false);
                if (_statusCard.Visible && _statusCard.Bottom > auroraTop) _statusCard.Invalidate(false);
                if (_projectCard.Visible && _projectCard.Bottom > auroraTop) _projectCard.Invalidate(false);
                if (_pixCard.Visible && _pixCard.Bottom > auroraTop) _pixCard.Invalidate(false);
                if (_settingsBtn.Visible && _settingsBtn.Bottom > auroraTop) _settingsBtn.Invalidate(false);
            }
        };
        _watch.Tick += (_, _) => WatchGame();
        _watch.Start();
        _consoleTimer.Tick += (_, _) => UpdateConsole();
        _consoleTimer.Start();
        ApplyLanguage();
        ShowPage(0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        BeginInvoke(() => Setup(false));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _stage.Paused = _page != 0 || _gameRunning || WindowState == FormWindowState.Minimized;
    }

    /// <summary>
    /// The game is the visible runtime process, not every helper named bravice.exe.
    /// Warm/preload workers can briefly use the same executable name without a game window.
    /// </summary>
    /// <summary>The runtime's processes: bravice.exe, and victory.exe of a port folder of before the rename.</summary>
    private static Process[] RuntimeProcesses() =>
        [.. Process.GetProcessesByName("bravice"), .. Process.GetProcessesByName("victory")];

    private bool IsGameWindowOpen()
    {
        string? expected = RuntimePath;
        foreach (var process in RuntimeProcesses())
        {
            using (process)
            {
                try
                {
                    process.Refresh();
                    if (process.HasExited || process.MainWindowHandle == IntPtr.Zero) continue;
                    if (expected == null) return true;
                    var actual = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(actual) &&
                        string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch
                {
                    // Access to another process can be denied. Do not turn an inaccessible
                    // helper into a false "Playing" state.
                }
            }
        }
        return false;
    }

    /// <summary>Poll the actual game window; stale helper processes must not keep "Playing" stuck.</summary>
    private void WatchGame()
    {
        bool running = IsGameWindowOpen();
        if (running)
        {
            _sawGame = true;
            if (_minimizeOnGame)
            {
                _minimizeOnGame = false;
                WindowState = FormWindowState.Minimized;
            }
        }
        // The preparation before the game, from the script's output; else the one beside it.
        (string Step, long Made, long Total)? live;
        lock (_scriptLock) live = _live;
        var prep = live is { } l ? (l.Made, l.Total) : ReadPrep();
        string? step = live?.Step;
        bool changed = running != _gameRunning || prep != _prep || step != _prepStep;
        _gameRunning = running; _prep = prep; _prepStep = step;
        if (changed || PlayStage != _shownStage) RefreshHome();
        _stage.Paused = _page != 0 || _gameRunning || WindowState == FormWindowState.Minimized;
        UpdateConsole();
    }

    /// <summary>
    /// The console on the home card: shown while the game is prepared or started ("preparing",
    /// "executing") and after a failure; hidden when nothing runs and while the game is played.
    /// Takes in the lines read since, the last 400 kept.
    /// </summary>
    private void UpdateConsole()
    {
        if (!_consoleNew.IsEmpty)
        {
            var sb = new System.Text.StringBuilder();
            while (_consoleNew.TryDequeue(out var line)) sb.Append(line).Append("\r\n");
            if (_cmd.Lines.Length > 600)
                _cmd.Text = string.Join("\r\n", _cmd.Lines.TakeLast(400)) + "\r\n";
            _cmd.AppendText(sb.ToString());
        }
        bool show = _page == 0 && ConsoleShown(PlayStage, _consoleError, _selected?.IsMatport == true, _cmd.Height);
        if (_cmd.Visible != show) _cmd.Visible = show;
        if (_consoleClose.Visible != (show && _consoleError)) _consoleClose.Visible = show && _consoleError;
        _cmd.ForeColor = _consoleError ? Theme.Red : Theme.Muted;
    }

    /// <summary>Whether the console shows: the port's game, room for it, and a preparation or start
    /// running, or a failure to show.</summary>
    internal static bool ConsoleShown(string stage, bool error, bool matport, int height) =>
        matport && height >= 40 && (error || stage is "preparing" or "executing");

    /// <summary>The step of the preparation before the game ("shaders", "pipelines", "library"); null beside it.</summary>
    private string? _prepStep;

    /// <summary>
    /// Where a PLAY stands, for the button: "preparing" (the script checks the runtime and NVIDIA's
    /// files, or prepares the shaders before the game), "executing" (the game starts, its window not
    /// shown yet), "playing" (its window is open), "idle" (nothing runs: the game closed).
    /// </summary>
    private string PlayStage
    {
        get
        {
            if (_gameRunning) return "playing";
            if (!ScriptRunning) return "idle";
            bool starting;
            lock (_scriptLock) starting = _starting;
            return _prepStep != null || !starting ? "preparing" : "executing";
        }
    }

    private string _shownStage = "idle";

    // ---- first start: the port's folder, then the game's executable ---------------------------

    private void Setup(bool force)
    {
        if (force || FindRepositoryRoot() == null)
        {
            MessageBox.Show(this, T(
                "Bem-vindo ao BRA VIce!\n\nBaixou o .exe e o zip?\n\nSelecione a pasta do port (zip depois de extrair).",
                "Welcome to BRA VIce!\n\nDid you download the .exe and the zip?\n\nSelect the port's folder (the zip, once extracted)."),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (!ChooseMatportRepository(quiet: true)) return;
        }
        var matport = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (force || matport == null || !File.Exists(matport.ExecutablePath))
        {
            MessageBox.Show(this, T(
                "Agora escolha o executável do jogo: game_scarlett_master.exe, na pasta do seu jogo.",
                "Now pick the game's executable: game_scarlett_master.exe, in your game's folder."),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
            PickGameExecutable();
        }
    }

    private bool PickGameExecutable()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "game_scarlett_master.exe|game_scarlett_master.exe|" + T("Executáveis", "Executables") + " (*.exe)|*.exe",
            Title = T("Onde está o game_scarlett_master.exe?", "Where is game_scarlett_master.exe?"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        var path = Path.GetFullPath(dialog.FileName);
        if (!Path.GetFileName(path).Equals("game_scarlett_master.exe", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, T("Esse não é o game_scarlett_master.exe.", "That is not game_scarlett_master.exe."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (game == null)
        {
            game = new GameEntry
            {
                Name = "GTA VI",
                IsMatport = true,
                // What ran best: Series S 720p, DLSS performance and frame generation 2x on NVIDIA;
                // Series S with the game's own upscaler on AMD.
                ConsoleProfile = "series-s",
                DlssMode = "performance",
                FrameGeneration = Gpu.DlssPossible,
            };
            _settings.Games.Insert(0, game);
        }
        game.ExecutablePath = path;
        game.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        _selected = game;
        // The play script reads the game's path from game-path.txt too.
        var root = FindRepositoryRoot();
        if (root != null) try { File.WriteAllText(Path.Combine(root, "game-path.txt"), path); } catch { }
        try { Save(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, T($"Não foi possível salvar o executável: {ex.Message}", $"Could not save the executable: {ex.Message}"),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        try { LoadOptions(); }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                T($"Executável salvo, mas não foi possível atualizar as opções: {ex.Message}",
                  $"Executable saved, but the options could not be refreshed: {ex.Message}"),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        RefreshHome();
        return true;
    }

    // ---- frame --------------------------------------------------------------------------------

    private void Add(int page, Control c)
    {
        _stage.Controls.Add(c);
        if (page >= 0) _pages[page].Add(c);
    }

    private void BuildFrame()
    {
        // Minimal top navigation: Home pill + Settings gear button right beside it (matching left sidebar gear!)
        _homeTab.Click += (_, _) => ShowPage(0);
        _settingsTopBtn.Click += (_, _) => ShowPage(_page >= 1 ? _page : _lastSettingsPage);
        _settingsBar.TabSelected += idx => ShowPage(idx + 1);
        _stage.Controls.Add(_homeTab);
        _stage.Controls.Add(_settingsTopBtn);
        _stage.Controls.Add(_settingsBar);

        _langBox.Size = new Size(104, 38);
        _langPt.Location = new Point(4, 4);
        _langEn.Location = new Point(54, 4);
        _langPt.Click += (_, _) => SetLanguage("pt-BR");
        _langEn.Click += (_, _) => SetLanguage("en");
        _langBox.Controls.AddRange([_langPt, _langEn]);
        _stage.Controls.Add(_langBox);
        _gear.Click += (_, _) => ShowPage(_page >= 1 ? _page : _lastSettingsPage);
        _stage.Controls.Add(_gear);
        _prev.Visible = false;
        _nextSlide.Visible = false;
    }

    private void SetLanguage(string wanted)
    {
        if (_settings.Language == wanted) return;
        SaveOptions(false);
        _settings.Language = wanted;
        Save();
        ApplyLanguage();
    }

    private void UpdateLanguageToggle()
    {
        bool en = English;
        _langPt.Active = !en;
        _langEn.Active = en;
        _langPt.Fill = !en ? Color.FromArgb(190, 44, 52, 74) : Color.FromArgb(0, 0, 0, 0);
        _langEn.Fill = en ? Color.FromArgb(190, 44, 52, 74) : Color.FromArgb(0, 0, 0, 0);
        _langPt.Ink = !en ? Color.White : GlassMuted;
        _langEn.Ink = en ? Color.White : GlassMuted;
        _langPt.Invalidate();
        _langEn.Invalidate();
    }

    private string _railKey = "";

    private void RefreshRail()
    {
        var list = _settings.Games.OrderByDescending(g => g.IsMatport).ThenByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayedUtc).Take(9).ToList();
        var key = string.Join("|", list.Select(g => $"{g.Id}:{g.CoverPath}")) + "::" + (_selected?.Id ?? "");
        if (key == _railKey && _stage.Controls.OfType<RailButton>().Any()) return;
        _railKey = key;
        foreach (var old in _stage.Controls.OfType<RailButton>().ToList()) { _stage.Controls.Remove(old); old.Dispose(); }
        int y = 20;
        foreach (var game in list)
        {
            var cover = GameCard.LoadCover(game.CoverPath) ?? (game.IsMatport && Theme.Asset("gta6-vi.png") is { } vi ? new Bitmap(vi) : null);
            var b = new RailButton(cover)
            {
                Initials = game.IsMatport ? "VI" : Theme.Initials(game.Name),
                Picked = ReferenceEquals(game, _selected),
                Badge = "",
                Location = new Point(12, y),
            };
            b.Click += (_, _) => { Select(game); ShowPage(0); };
            _stage.Controls.Add(b);
            y += 58;
        }
        var add = new RailButton { DrawIcon = TablerIcons.Icon("plus"), Location = new Point(12, y) };
        add.Click += (_, _) => AddGame();
        _stage.Controls.Add(add);
    }

    private void ShowPage(int page)
    {
        if (_page == 1 || _page == 2) SaveOptions(false);
        _page = page;
        if (page >= 1) _lastSettingsPage = page;
        _stage.SuspendLayout();
        for (int i = 0; i < _pages.Count; i++)
            foreach (var c in _pages[i]) c.Visible = i == page;
        bool inSettings = page >= 1;
        _settingsBar.Visible = inSettings;
        if (inSettings) _settingsBar.ActiveIndex = page - 1;
        _homeTab.Active = page == 0;
        _homeTab.Ink = page == 0 ? Color.White : Color.FromArgb(215, 232, 240, 252);
        _homeTab.Invalidate();
        _settingsTopBtn.Active = inSettings;
        _settingsTopBtn.Fill = inSettings ? Color.FromArgb(225, 48, 56, 82) : Color.FromArgb(148, 20, 24, 36);
        _settingsTopBtn.Ink = inSettings ? Theme.Pink : Color.FromArgb(235, 242, 252);
        _settingsTopBtn.Invalidate();
        _gear.Active = inSettings;
        _gear.Ink = inSettings ? Theme.Pink : Color.FromArgb(235, 242, 252);
        _gear.Invalidate();
        _stage.ResumeLayout();
        _stage.Paused = _page != 0 || _gameRunning || WindowState == FormWindowState.Minimized;
        if (page == 0) RefreshHome();
        if (page == 1 || page == 2) LoadOptions();
        if (page == 3) RefreshGames();
        UpdateConsole();
        _stage.Invalidate(false);
    }

    private void LayoutAll()
    {
        int w = _stage.ClientSize.Width, h = _stage.ClientSize.Height;
        if (w < 400 || h < 300) return;
        int left = Stage.RailWidth + 36, top = Stage.TopHeight + 16, right = w - 36, bottom = h - 28;
        _homeTab.Location = new Point(left, 16);
        _settingsTopBtn.Location = new Point(_homeTab.Right + 10, 16);
        _langBox.Location = new Point(right - _langBox.Width, 17);
        _gear.Location = new Point(14, h - 68);

        // User-first 2-zone Liquid Glass Home layout (ZERO wrapper panel -> ZERO Aurora cutout anywhere!):
        // Left: Hero Identity (drawn atomically on Stage) -> Quick Setup Liquid Glass -> Play CTA Row -> Open Showcase
        // Right: System Status (2x2) -> Project & In-Game Shortcuts -> Pix Support (all Liquid Glass)
        int rightColW = 356;
        int gap = 28;
        int cw = Math.Max(540, right - left - rightColW - gap);
        int ch = bottom - top;

        // 1. Horizontal Hero Identity lockup (stage coordinates — painted directly inside Stage.OnPaint!)
        bool hasLogo = _selected?.IsMatport == true && Theme.Asset("gta6-logo.png") != null;
        _title.SetBounds(left, top + 6, hasLogo ? 184 : Math.Min(420, cw - 20), hasLogo ? 126 : 64);
        int infoX = left + (hasLogo ? 206 : 0);
        int infoW = Math.Max(240, (left + cw) - infoX - 8);
        bool hasXbox = _selected?.IsMatport == true && Theme.Asset("xbox-white.png") != null;
        _xboxIcon.SetBounds(infoX, top + (hasLogo ? 22 : 76), 20, 20);
        _platformTitle.SetBounds(infoX + (hasXbox ? 28 : 0), top + (hasLogo ? 18 : 72), infoW - (hasXbox ? 28 : 0), 28);
        _subtitle.SetBounds(infoX, top + (hasLogo ? 52 : 104), infoW, 24);
        _summary.SetBounds(infoX, top + (hasLogo ? 80 : 130), infoW, 44);

        // 2. Quick Setup Liquid Glass Card (directly on Stage, aligned cleanly with Play CTA row)
        int setupY = top + 148;
        int setupH = 158;
        int setupW = Math.Min(cw, _play.Width + 14 + _settingsBtn.Width);
        _setupCard.SetBounds(left, setupY, setupW, setupH);
        _setupHeading.SetBounds(20, 16, setupW - 40, 18);
        _profileHint.SetBounds(20, 36, setupW - 40, 20);
        int btnW = (setupW - 40 - 12) / 2;
        _seriesX.SetBounds(20, 64, btnW, 44);
        _seriesS.SetBounds(20 + btnW + 12, 64, btnW, 44);
        _modMenu.SetBounds(20, 118, setupW - 40, 30);

        // 3. Primary Action Row (directly on Stage — open space to the right gets 100% seamless Aurora!)
        int playY = setupY + setupH + 22;
        _play.Location = new Point(left, playY);
        _settingsBtn.Location = new Point(_play.Right + 14, playY);

        // 4. Inline Live Console (only visible during prep/launch/error — otherwise open for Slide + Aurora!)
        int consoleTop = playY + _play.Height + 18;
        int consoleH = Math.Max(0, bottom - consoleTop - 4);
        _cmd.SetBounds(left, consoleTop, cw, consoleH);
        _consoleClose.Location = new Point(_cmd.Right - _consoleClose.Width - 18, consoleTop + 2);

        // Right Column (3 balanced Liquid Glass cards: Status 2x2 -> Project & Shortcuts -> Pix)
        int rx = right - rightColW;
        int rGap = 16;
        int statusH = 180;
        int projH = 224;
        int pixH = 172;
        int availRight = bottom - (top + 6);
        if (statusH + projH + pixH + rGap * 2 > availRight)
        {
            rGap = 12;
            statusH = 168;
            projH = 212;
            pixH = 166;
        }

        // Card 1: System Status (2x2 grid)
        _statusCard.SetBounds(rx, top + 6, rightColW, statusH);
        _statusHeading.SetBounds(20, 16, rightColW - 40, 18);
        int colW = (rightColW - 48) / 2;
        int col0X = 20, col1X = 20 + colW + 8;
        int row0Y = 44, row1Y = 104;
        _statusKey[0].SetBounds(col0X, row0Y, colW, 17);
        _statusValue[0].SetBounds(col0X, row0Y + 19, colW, 24);
        _statusKey[1].SetBounds(col1X, row0Y, colW, 17);
        _statusValue[1].SetBounds(col1X, row0Y + 19, colW, 24);
        _statusKey[2].SetBounds(col0X, row1Y, colW, 17);
        _statusValue[2].SetBounds(col0X, row1Y + 19, colW, 24);
        _statusKey[3].SetBounds(col1X, row1Y, colW, 17);
        _statusValue[3].SetBounds(col1X, row1Y + 19, colW, 24);
        _prepBar.SetBounds(col0X, row1Y + 46, colW - 8, 6);

        // Card 2: Project Actions (side-by-side) + In-game Shortcuts
        _projectCard.SetBounds(rx, _statusCard.Bottom + rGap, rightColW, projH);
        _projectHeading.SetBounds(20, 16, rightColW - 40, 18);
        _projectNote.SetBounds(20, 37, rightColW - 40, 20);
        int halfBtnW = (rightColW - 40 - 10) / 2;
        _updates.SetBounds(20, 65, halfBtnW, 40);
        _github.SetBounds(20 + halfBtnW + 10, 65, halfBtnW, 40);
        _keysHeading.SetBounds(20, 120, rightColW - 40, 18);
        _keysBody.SetBounds(20, 141, rightColW - 40, Math.Max(56, projH - 150));

        // Card 3: Pix Support (clean Liquid Glass card right below Project)
        int pixTop = _projectCard.Bottom + rGap;
        _pixCard.SetBounds(rx, pixTop, rightColW, pixH);
        int qrSide = Math.Min(130, pixH - 36);
        _pixQr.SetBounds(16, (pixH - qrSide) / 2, qrSide, qrSide);
        int pixTextX = 16 + qrSide + 14;
        int pixTextW = rightColW - pixTextX - 16;
        _pixTitle.SetBounds(pixTextX, 20, pixTextW, 24);
        _pixNote.SetBounds(pixTextX, 46, pixTextW, 56);
        _pixCopy.SetBounds(pixTextX, pixH - 56, pixTextW, 38);

        // Unified Settings Hub (gliding segmented tab bar + redesigned fluid pages)
        int settingsW = right - left;
        int barW = Math.Min(settingsW, 780);
        _settingsBar.SetBounds(left, Stage.TopHeight + 4, barW, 44);
        int settingsTop = _settingsBar.Bottom + 14;
        int settingsH = Math.Max(260, bottom - settingsTop);
        foreach (var card in new[] { _perfCard, _gfxCard, _libCard, _toolsCard, _helpCard })
            card.SetBounds(left, settingsTop, settingsW, settingsH);

        int pw = _perfCard.Width, ph = _perfCard.Height;

        // 1. Performance page layout
        _perfSave.Location = new Point(pw - _perfSave.Width - 26, 22);
        _warm.Location = new Point(_perfSave.Left - _warm.Width - 10, 22);
        _perfTitle.SetBounds(28, 18, Math.Max(200, _warm.Left - 44), 34);
        _perfNote.SetBounds(28, 52, Math.Max(200, _warm.Left - 44), 22);
        _perfScroll.SetBounds(24, 86, pw - 48, ph - 106);
        LayoutSettingList(_perfList, _perfScroll.Width - 18);
        _perfScroll.SyncContentHeight();

        // 2. Graphics page layout (4 modern preset ActionTiles + GlideSelect/SquishSwitch rows)
        _gfxSave.Location = new Point(pw - _gfxSave.Width - 26, 22);
        _gfxTitle.SetBounds(28, 18, Math.Max(200, _gfxSave.Left - 44), 34);
        _gfxNote.SetBounds(28, 52, Math.Max(200, _gfxSave.Left - 44), 22);
        int presetGap = 12;
        int presetW = (pw - 56 - presetGap * 3) / 4;
        for (int i = 0; i < _presets.Length; i++)
            _presets[i].SetBounds(28 + i * (presetW + presetGap), 86, presetW, 64);
        _gfxScroll.SetBounds(24, 164, pw - 48, ph - 184);
        LayoutSettingList(_gfxList, _gfxScroll.Width - 18);
        _gfxScroll.SyncContentHeight();

        // 3. Library page layout (modern rounded search pill + action buttons + grid)
        _add.Location = new Point(pw - _add.Width - 26, 22);
        _remove.Location = new Point(_add.Left - _remove.Width - 10, 22);
        _favorite.Location = new Point(_remove.Left - _favorite.Width - 10, 22);
        _editGame.Location = new Point(_favorite.Left - _editGame.Width - 10, 22);
        _libTitle.SetBounds(28, 18, Math.Max(160, Math.Min(360, _editGame.Left - 40)), 34);
        _libNote.SetBounds(28, 52, Math.Max(180, _editGame.Left - 40), 20);
        _searchBox.SetBounds(28, 82, 320, 38);
        _search.SetBounds(38, 10, _searchBox.Width - 52, 20);
        _gridScroll.SetBounds(24, 132, pw - 48, ph - 152);

        // 4. Tools page layout (system summary card + 2-column scrollable ActionTile grid)
        _toolsTitle.SetBounds(28, 18, pw - 56, 34);
        _toolsSub.SetBounds(28, 52, pw - 56, 20);
        _toolsInfoCard.SetBounds(28, 82, pw - 56, 82);
        _toolsNote.SetBounds(18, 11, _toolsInfoCard.Width - 36, 62);
        _toolsScroll.SetBounds(24, 176, pw - 48, ph - 196);
        LayoutToolTiles(_toolsScroll.Width - 18);
        _toolsScroll.SyncContentHeight();

        // 5. Help page layout (clean 2-column guide + Pix & quick links)
        _helpTitle.SetBounds(28, 18, pw - 56, 34);
        _helpSub.SetBounds(28, 52, pw - 56, 20);
        int helpRightW = 356;
        int helpLeftW = Math.Max(320, pw - 56 - helpRightW - 22);
        _helpGuideCard.SetBounds(28, 86, helpLeftW, ph - 110);
        _helpNote.SetBounds(22, 20, _helpGuideCard.Width - 44, _helpGuideCard.Height - 40);
        int hrx = pw - 28 - helpRightW;
        _helpPix.SetBounds(hrx, 86, helpRightW, 174);
        _helpPixQr.SetBounds(16, 21, 132, 132);
        _helpPixTitle.SetBounds(162, 20, helpRightW - 178, 26);
        _helpPixNote.SetBounds(162, 48, helpRightW - 178, 54);
        _helpPixCopy.SetBounds(162, 114, helpRightW - 178, 40);
        _helpLogsTile.SetBounds(hrx, _helpPix.Bottom + 14, helpRightW, 68);
        _helpGitHubTile.SetBounds(hrx, _helpLogsTile.Bottom + 12, helpRightW, 68);
        RefreshRail();
    }

    private static void LayoutSettingList(Panel list, int contentWidth)
    {
        int w = Math.Max(460, contentWidth);
        foreach (Control c in list.Controls)
        {
            if (c is SettingRowCard card)
            {
                card.Width = w;
                foreach (Control child in card.Controls)
                {
                    if (child is GlideSelect gs)
                    {
                        int gw = Math.Clamp((int)(w * 0.34f), 220, 310);
                        gs.SetBounds(w - gw - 16, (card.Height - 36) / 2, gw, 36);
                    }
                    else if (child is SquishSwitch sw)
                    {
                        sw.SetBounds(w - sw.TrackWidth - 20, (card.Height - sw.Height) / 2, sw.TrackWidth + 4, sw.Height);
                    }
                }
            }
            else if (c is Label lbl)
            {
                lbl.Width = Math.Max(300, w - 16);
            }
            else if (c is Caption cap)
            {
                cap.Width = Math.Max(300, w - 16);
            }
        }
    }

    private void LayoutToolTiles(int contentWidth)
    {
        int w = Math.Max(460, contentWidth);
        int cols = w >= 720 ? 2 : 1;
        int gap = 12;
        int tileW = (w - gap * (cols - 1)) / cols;
        int tileH = 72;
        for (int i = 0; i < _toolTiles.Count; i++)
        {
            int col = i % cols;
            int row = i / cols;
            _toolTiles[i].SetBounds(col * (tileW + gap), row * (tileH + gap), tileW, tileH);
        }
    }

    // ---- home ---------------------------------------------------------------------------------

    private static void DrawCaption(Graphics g, Caption cap)
    {
        if (string.IsNullOrEmpty(cap.Text) || cap.Width <= 0 || cap.Height <= 0) return;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var brush = new SolidBrush(cap.ForeColor);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(cap.Text, cap.Font, brush, new RectangleF(cap.Left, cap.Top, cap.Width, cap.Height), fmt);
    }

    /// <summary>Paints Home Hero logo &amp; text directly inside Stage's single double-buffered frame (zero cutout, zero flicker).</summary>
    private void PaintHomeHero(Graphics g)
    {
        if (_page != 0) return;
        Theme.Smooth(g);
        if (_title.LogoImage is { } logo)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Min((float)_title.Width / logo.Width, (float)_title.Height / logo.Height);
            float lw = logo.Width * scale, lh = logo.Height * scale;
            g.DrawImage(logo, _title.Left, _title.Top + (_title.Height - lh) * 0.5f, lw, lh);
        }
        else if (!string.IsNullOrEmpty(_title.Text))
        {
            using var tb = new SolidBrush(Theme.Text);
            using var tf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(_title.Text, _title.Font, tb, new RectangleF(_title.Left, _title.Top, _title.Width, _title.Height), tf);
        }
        if (_xboxIcon.Visible && _xboxIcon.Image is { } xb)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(xb, _xboxIcon.Bounds);
        }
        DrawCaption(g, _platformTitle);
        DrawCaption(g, _subtitle);
        DrawCaption(g, _summary);
    }

    private void BuildHome()
    {
        var xbox = Theme.Asset("xbox-white.png");
        _xboxIcon.Image = xbox;
        _seriesX.ImageIcon = xbox;
        _seriesS.ImageIcon = xbox;

        // Only interactive controls are child HWNDs — all static text & QR paint atomically inside each card's CustomPaint!
        _setupCard.Controls.AddRange([_seriesX, _seriesS, _modMenu]);
        _setupCard.CustomPaint = g =>
        {
            DrawCaption(g, _setupHeading);
            DrawCaption(g, _profileHint);
        };

        _consoleClose.Click += (_, _) => { _consoleError = false; UpdateConsole(); };
        _seriesX.Click += (_, _) => SetConsole("series-x");
        _seriesS.Click += (_, _) => SetConsole("series-s");
        _play.Font = Theme.Ui(12.5f, FontStyle.Bold);
        _play.Click += (_, _) => LaunchSelected();
        _settingsBtn.Click += (_, _) => ShowPage(1);
        _modMenu.Changed += (_, _) => { if (_selected != null) { _selected.ModMenu = _modMenu.On; Save(); RefreshHome(); } };

        _statusCard.Controls.Add(_prepBar);
        _statusCard.CustomPaint = g =>
        {
            DrawCaption(g, _statusHeading);
            for (int i = 0; i < 4; i++)
            {
                DrawCaption(g, _statusKey[i]);
                DrawCaption(g, _statusValue[i]);
            }
        };

        _updates.Click += async (_, _) => await UpdatePort();
        _github.Click += (_, _) => OpenUrl(ProjectUrl);
        _projectCard.Controls.AddRange([_updates, _github]);
        _projectCard.CustomPaint = g =>
        {
            DrawCaption(g, _projectHeading);
            DrawCaption(g, _projectNote);
            if (_keysHeading.Visible)
            {
                DrawCaption(g, _keysHeading);
                DrawCaption(g, _keysBody);
            }
        };

        _pixQr.Image = Pix.Qr();
        _pixCard.Controls.Add(_pixCopy);
        _pixCard.CustomPaint = g =>
        {
            if (_pixQr.Image is { } qr)
            {
                Theme.Smooth(g);
                var qrRect = _pixQr.Bounds;
                using (var qp = Theme.Round(new RectangleF(qrRect.X, qrRect.Y, qrRect.Width, qrRect.Height), 10f))
                using (var wb = new SolidBrush(Color.White))
                    g.FillPath(wb, qp);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(qr, Rectangle.Inflate(qrRect, -4, -4));
            }
            DrawCaption(g, _pixTitle);
            DrawCaption(g, _pixNote);
        };

        _pixCopy.Font = Theme.Ui(9.5f, FontStyle.Bold);
        _pixCopy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Pix.Payload); } catch { return; }
            _pixCopy.Text = T("Copiado!", "Copied!");
            var back = new System.Windows.Forms.Timer { Interval = 2000 };
            back.Tick += (_, _) => { back.Stop(); back.Dispose(); _pixCopy.Text = T("Copiar Pix", "Copy Pix"); };
            back.Start();
        };

        // Add controls directly to Stage (no _homeCard box blocking Aurora!)
        Add(0, _setupCard);
        Add(0, _play);
        Add(0, _settingsBtn);
        _stage.Controls.Add(_cmd);
        _stage.Controls.Add(_consoleClose);
        _consoleClose.BringToFront();
        Add(0, _statusCard);
        Add(0, _projectCard);
        Add(0, _pixCard);
    }

    private string? RuntimePath => FindRepositoryRoot() is { } root ? Compat.RuntimeIn(root) : null;
    private static string DefaultPipelinesFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bravice", "cache-nv9");
    /// <summary>Where the shaders and pipelines are kept: the one chosen in Tools, else the default.</summary>
    private string PipelinesFolder => !string.IsNullOrWhiteSpace(_settings.PipelinesPath) ? _settings.PipelinesPath : DefaultPipelinesFolder;
    private string PreloadMarker => Path.Combine(PipelinesFolder, "matport-preload-ok.txt");

    /// <summary>
    /// The chosen folder goes to everything the launcher starts (the play script, the game, the
    /// preparation, the F1 menu's restarts) as BRAVICE_CACHE_DIR, which they inherit.
    /// </summary>
    private void UsePipelinesFolder() =>
        Environment.SetEnvironmentVariable("BRAVICE_CACHE_DIR", string.IsNullOrWhiteSpace(_settings.PipelinesPath) ? null : _settings.PipelinesPath);

    /// <summary>What a folder holds of earlier runs: translated shaders and made pipelines.</summary>
    private static (int Shaders, long PipelinesMb, bool Any) PipelinesIn(string folder)
    {
        try
        {
            int shaders = Directory.Exists(Path.Combine(folder, "shaders"))
                ? Directory.EnumerateFiles(Path.Combine(folder, "shaders"), "*", SearchOption.AllDirectories).Take(100_000).Count() : 0;
            long bytes = 0;
            var pipelines = Path.Combine(folder, "pipelines");
            if (Directory.Exists(pipelines))
                foreach (var f in Directory.EnumerateFiles(pipelines, "*", SearchOption.AllDirectories)) bytes += new FileInfo(f).Length;
            return (shaders, bytes >> 20, shaders > 0 || bytes > 0);
        }
        catch (Exception) { return (0, 0, false); }
    }

    /// <summary>
    /// Tools → "Pasta dos pipelines": where the shaders and pipelines are (or will be). Choosing
    /// another port's folder of them reuses what it holds: the preparation makes only what is not
    /// there (a translation it finds is not made again; a pipeline whose record is there is not
    /// made again, whichever port folder made it).
    /// </summary>
    private void ChoosePipelinesFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Selecione a pasta dos pipelines (a que tem as pastas \"shaders\" e \"pipelines\"), ou uma pasta vazia para guardá-los",
                "Select the pipelines folder (the one with the \"shaders\" and \"pipelines\" folders), or an empty folder to keep them in"),
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(PipelinesFolder) ? PipelinesFolder : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var chosen = dialog.SelectedPath;
        // A pick of the folder inside (…\shaders or …\pipelines) means the one above it.
        var name = Path.GetFileName(chosen.TrimEnd(Path.DirectorySeparatorChar)).ToLowerInvariant();
        if ((name == "shaders" || name == "pipelines") && Directory.GetParent(chosen) is { } up) chosen = up.FullName;
        var root = FindRepositoryRoot();
        if (root != null && chosen.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(Path.Combine(chosen, "pipelines")))
        {
            if (MessageBox.Show(this, T(
                    "Essa pasta fica dentro da pasta do port. Se você apagar o port, os pipelines vão junto.\n\nUsar mesmo assim?",
                    "That folder is inside the port's folder. If you delete the port, the pipelines go with it.\n\nUse it anyway?"),
                    "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        }
        var (shaders, mb, any) = PipelinesIn(chosen);
        _settings.PipelinesPath = string.Equals(Path.GetFullPath(chosen).TrimEnd('\\'), Path.GetFullPath(DefaultPipelinesFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : chosen;
        try { Save(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        UsePipelinesFolder();
        ApplyLanguage();
        RefreshHome();
        MessageBox.Show(this, any
            ? T($"Pasta dos pipelines: {chosen}\n\nEncontrados: {shaders:N0} shaders traduzidos e {mb:N0} MB de pipelines. Eles serão usados no próximo JOGAR; só o que não estiver lá será preparado.",
                $"Pipelines folder: {chosen}\n\nFound: {shaders:N0} translated shaders and {mb:N0} MB of pipelines. They are used from the next PLAY; only what is not there is prepared.")
            : T($"Pasta dos pipelines: {chosen}\n\nEla está vazia: os shaders e pipelines serão preparados e guardados nela a partir do próximo JOGAR.",
                $"Pipelines folder: {chosen}\n\nIt is empty: shaders and pipelines are prepared and kept in it from the next PLAY."),
            "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>
    /// Whether the last finished preload was for this runtime: the play script writes its key
    /// ("layer &lt;bytes&gt; &lt;ticks&gt; | game … | driver … | …") to the marker only once the preload
    /// ends well. A marker of another runtime (an older download, another folder) is no
    /// preparation of this one, so the status says so rather than "prepared".
    /// </summary>
    private bool ShadersPreparedFor(string runtimePath)
    {
        try
        {
            if (!File.Exists(PreloadMarker)) return false;
            var exe = new FileInfo(runtimePath);
            var key = File.ReadAllText(PreloadMarker).Trim();
            return key.StartsWith($"layer {exe.Length} {exe.LastWriteTimeUtc.Ticks} ", StringComparison.Ordinal);
        }
        catch (Exception) { return false; }
    }

    private static string PrepFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bravice", "prep-progress.txt");

    /// <summary>
    /// The shader preparation running beside the game: the play script's `bravice preload` writes
    /// "made total" (and "done" at the end) to <see cref="PrepFile"/>; null when none runs.
    /// </summary>
    private static (long Made, long Total)? ReadPrep()
    {
        try
        {
            if (!File.Exists(PrepFile)) return null;
            var w = File.ReadAllText(PrepFile).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 2 || !long.TryParse(w[0], out var made) || !long.TryParse(w[1], out var total)) return null;
            if (w.Length > 2 && w[2] == "done") return null;
            return (made, total);
        }
        catch (Exception) { return null; }
    }

    private void RefreshHome()
    {
        var game = _selected;
        bool matport = game?.IsMatport == true;
        bool root = FindRepositoryRoot() != null;
        bool runtime = RuntimePath is { } rp && File.Exists(rp);
        bool shaders = runtime && ShadersPreparedFor(RuntimePath!);
        _kicker.Text = matport ? T("◆  LEONIDA  ·  VICE CITY  ·  MATPORT VI", "◆  LEONIDA  ·  VICE CITY  ·  MATPORT VI") : T("◆  BIBLIOTECA DE JOGOS", "◆  GAME LIBRARY");
        _title.LogoImage = matport ? Theme.Asset("gta6-logo.png") : null;
        _title.Text = game == null ? "BRA VIce" : matport ? "GTA VI" : game.Name;
        _xboxIcon.Visible = matport && _xboxIcon.Image != null;
        _platformTitle.Text = matport ? T("Xbox Series no PC", "Xbox Series on PC") : game == null ? T("Bem-vindo ao BRA VIce", "Welcome to BRA VIce") : game.Name;
        _setupCard.Visible = matport;
        _keysHeading.Visible = _keysBody.Visible = matport;
        _seriesX.Visible = _seriesS.Visible = matport;
        _modMenu.Visible = matport;
        _settingsBtn.Visible = matport;
        _play.Visible = game != null;
        if (matport)
        {
            bool s = game!.ConsoleProfile == "series-s";
            _seriesX.Active = !s; _seriesS.Active = s;
            _seriesX.Fill = !s ? Color.FromArgb(198, 44, 54, 80) : Color.FromArgb(112, 20, 25, 38);
            _seriesS.Fill = s ? Color.FromArgb(198, 44, 54, 80) : Color.FromArgb(112, 20, 25, 38);
            _seriesX.Ink = s ? GlassMuted : Color.White; _seriesS.Ink = s ? Color.White : GlassMuted;
            _seriesX.Invalidate(); _seriesS.Invalidate();
            _modMenu.On = game.ModMenu;
            string up = Gpu.DlssPossible ? "DLSS" : "FSR";
            string dlss = game.DlssMode == "off" ? T($"{up} desligado", $"{up} off") : $"{up} {game.DlssMode}";
            string fg = game.FrameGeneration ? T($"Frame Gen {(Gpu.DlssPossible ? game.FrameGenerationMultiplier : 2)}x", $"Frame Gen {game.FrameGenerationMultiplier}x") : T("Sem Frame Gen", "No Frame Gen");
            _subtitle.Text = $"{Gpu.Main}  ·  {dlss}  ·  {fg}";
            _summary.Text = _gameRunning
                ? T("O jogo está rodando. O lançador fica em repouso para não consumir recursos.", "Game is running. The launcher rests to stay out of the way.")
                : _prepStep != null
                    ? T("Preparando shaders antes de abrir o jogo (acompanhe na barra abaixo). Clique em PREPARANDO para pausar sem perder o progresso.",
                        "Preparing shaders before launching (see progress below). Click PREPARING to pause without losing progress.")
                    : PlayStage == "preparing"
                        ? T("Conferindo o runtime e os arquivos gráficos necessários…", "Checking runtime and graphics files…")
                        : PlayStage == "executing"
                            ? T("Iniciando o jogo — a janela abrirá em instantes.", "Starting the game — its window will appear shortly.")
                            : T("Tudo configurado. Clique em JOGAR — na primeira vez os shaders são preparados automaticamente.", "Ready to play. Click PLAY — on first launch shaders are prepared automatically.");
        }
        else
        {
            _subtitle.Text = game == null ? T("Selecione a pasta do port e o executável do jogo para começar.", "Pick the port folder and game executable to get started.") : T("Jogo de PC", "PC game");
            _summary.Text = game == null ? T("Use o botão ⚙ no canto inferior esquerdo para configurar os caminhos.", "Use the ⚙ button in the bottom-left corner to set paths.") : "";
        }
        var stage = PlayStage;
        _shownStage = stage;
        _play.Text = stage switch
        {
            "preparing" => T("PREPARANDO…", "PREPARING…"),
            "executing" => T("EXECUTANDO…", "STARTING…"),
            "playing" => T("JOGANDO", "PLAYING"),
            _ => T("JOGAR", "PLAY"),
        };
        // (While preparing, a click stops it, after asking; starting and playing, it waits.)
        _play.Enabled = _update == null && stage is "idle" or "preparing";
        var card = Gpu.Main.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon(TM) ", "Radeon ").Replace("AMD Radeon ", "Radeon ");
        _statusValue[0].Text = card.Length > 18 ? card[..18] + "…" : card;
        _statusValue[1].Text = !root ? T("PASTA?", "FOLDER?") : runtime ? T("PRONTO", "READY") : T("NO 1º JOGO", "ON FIRST PLAY");
        _statusValue[2].Text = shaders ? T("PREPARADOS", "PREPARED") : T("NO 1º JOGO", "ON FIRST PLAY");
        if (_prep is { } p)
        {
            // (total 0: the translation step, before the count starts)
            float done = p.Total > 0 ? (float)p.Made / p.Total : 0f;
            _statusValue[2].Text = _prepStep switch
            {
                // Before the game, by step (the script's output): 1 of 3 translates, 2 makes the
                // missing pipelines, 3 fills the library the game loads at the start.
                "shaders" => p.Total > 0 ? T("1/3 TRADUZIDOS", "1/3 TRANSLATED") : T($"1/3 SHADERS {p.Made:N0}", $"1/3 SHADERS {p.Made:N0}"),
                "pipelines" => T($"2/3 PIPELINES {p.Made}/{p.Total}", $"2/3 PIPELINES {p.Made}/{p.Total}"),
                "library" => T($"3/3 BIBLIOTECA {done:P0}", $"3/3 LIBRARY {done:P0}"),
                _ => p.Total > 0 ? T($"PREPARANDO {done:P0}", $"PREPARING {done:P0}") : T("PREPARANDO…", "PREPARING…"),
            };
            // The translation's count has no total until it ends: the bar stands at its third.
            _prepBar.Done = _prepStep == "shaders" && p.Total == 0 ? 0.33f : done;
            _prepBar.Visible = true;
        }
        else _prepBar.Visible = false;
        _statusValue[3].Text = _gameRunning ? T("JOGANDO", "PLAYING") : InstalledVersion();
        // An update of the port (Tools/Home → Check for updates) borrows the bar, under the version cell (Col 1 Row 2).
        int colW = Math.Max(80, (_statusCard.Width - 48) / 2);
        int col0X = 20, col1X = 20 + colW + 8;
        int barY = Math.Max(130, _statusCard.Height - 24);
        if (_update is { } u)
        {
            _statusValue[3].Text = u.Text;
            _prepBar.SetBounds(col1X, barY, colW - 8, 6);
            _prepBar.Done = u.Done;
            _prepBar.Visible = true;
        }
        else _prepBar.SetBounds(col0X, barY, colW - 8, 6);
        _statusValue[1].ForeColor = runtime ? Theme.Green : Theme.Text;
        _statusValue[2].ForeColor = shaders ? Theme.Green : Theme.Text;
        _statusValue[3].ForeColor = _gameRunning ? Theme.Green : Theme.Text;
        RefreshRail();
        _stage.Invalidate(false);
        _setupCard.Invalidate(false);
        _statusCard.Invalidate(false);
        _projectCard.Invalidate(false);
        _pixCard.Invalidate(false);
    }

    private void SetStep(int i, string label, bool done)
    {
        _steps[i].Text = $"{(done ? "✓" : (i + 1).ToString())}   {label}";
        _steps[i].Active = done;
        _steps[i].Ink = done ? Theme.Orange : Theme.Text;
        _steps[i].Invalidate();
    }

    private void SetConsole(string profile)
    {
        if (_selected == null) return;
        _selected.ConsoleProfile = profile;
        Save(); RefreshHome();
    }

    // ---- performance (the layer) and graphics (the game's settings.xml) -------------------------

    private OptionRow Row(Panel into, List<OptionRow> rows, string label, ref int y, string[] keys, params (string, string)[] choices)
    {
        return Row(into, rows, label, "", ref y, keys, choices);
    }

    private OptionRow Row(Panel into, List<OptionRow> rows, string label, string subtitle, ref int y, string[] keys, params (string, string)[] choices)
    {
        // Detect boolean choices ("on"/"off" or "true"/"false") -> render with Framer-Motion-style SquishSwitch!
        bool isBool = choices.Length == 2 && (
            (choices.Any(c => c.Item2 == "on") && choices.Any(c => c.Item2 == "off")) ||
            (choices.Any(c => c.Item2 == "true") && choices.Any(c => c.Item2 == "false")));

        if (string.IsNullOrEmpty(subtitle) && isBool)
        {
            // Pull a concise helpful hint from the parenthetical notes if present
            var notes = choices
                .Select(c =>
                {
                    int p = c.Item1.IndexOf('(');
                    return p > 0 && c.Item1.EndsWith(')') ? c.Item1[(p + 1)..^1].Trim() : "";
                })
                .Where(s => s.Length > 0)
                .Distinct()
                .ToList();
            if (notes.Count > 0) subtitle = string.Join("  ·  ", notes);
        }

        int cardW = Math.Max(460, into.Width > 100 ? into.Width : 860);
        var card = new SettingRowCard { Title = label, Subtitle = subtitle, Left = 0, Top = y, Width = cardW, Height = string.IsNullOrEmpty(subtitle) ? 52 : 60 };
        OptionRow row;

        if (isBool)
        {
            string onVal = choices.Any(c => c.Item2 == "true") ? "true" : "on";
            string offVal = onVal == "true" ? "false" : "off";
            var sw = new SquishSwitch
            {
                TrackWidth = 52,
                TrackHeight = 28,
                Size = new Size(56, 32),
                TrackColor = Color.FromArgb(255, 39, 41, 52),
                TrackOnColor = Color.FromArgb(255, 245, 246, 250),
                ThumbColor = Color.FromArgb(255, 118, 124, 142),
                ThumbOnColor = Color.FromArgb(255, 22, 24, 34),
            };
            sw.SetBounds(cardW - sw.TrackWidth - 20, (card.Height - sw.Height) / 2, sw.TrackWidth + 4, sw.Height);
            card.Controls.Add(sw);
            row = new OptionRow { Keys = keys, Input = sw, SwitchBox = sw, OnValue = onVal, OffValue = offVal, Choices = choices };
        }
        else
        {
            var gs = new GlideSelect { Radius = 10, MinMenuWidth = 280 };
            gs.SetOptions(choices);
            int gw = Math.Clamp((int)(cardW * 0.34f), 220, 310);
            gs.SetBounds(cardW - gw - 16, (card.Height - 36) / 2, gw, 36);
            card.Controls.Add(gs);
            row = new OptionRow { Keys = keys, Input = gs, SelectBox = gs, Choices = choices };
        }

        row.WireEvents();
        into.Controls.Add(card);
        rows.Add(row);
        y += card.Height + 8;
        return row;
    }

    private void Section(Panel into, string text, ref int y)
    {
        if (y > 8) y += 8;
        var cap = new Caption(8.2f, FontStyle.Bold, Theme.Pink)
        {
            Text = text.ToUpperInvariant(),
            Left = 4,
            Top = y + 4,
            Width = 860,
            Height = 22,
        };
        into.Controls.Add(cap);
        y += 30;
    }

    private void BuildPerformance()
    {
        _perfCard.Controls.AddRange([_perfTitle, _perfNote, _perfSave, _warm, _perfScroll]);
        _perfSave.BringToFront(); _warm.BringToFront();
        _perfSave.Click += (_, _) => { SaveOptions(true); };
        _warm.Click += (_, _) => Warm();
        Add(1, _perfCard);
    }

    private void BuildPerformanceRows()
    {
        _perfList.SuspendLayout();
        _perfList.Controls.Clear();
        _perf.Clear();
        int y = 4;
        Section(_perfList, T("IMAGEM  ·  o que mais muda o FPS", "PICTURE  ·  what changes FPS the most"), ref y);
        _console = Row(_perfList, _perf, "Console", T("Series S é mais leve (8 GB VRAM); Series X exige 12 GB+.", "Series S is lighter (8 GB VRAM); Series X needs 12 GB+."), ref y, [],
            (T("Xbox Series S  (recomendado · 8 GB VRAM)", "Xbox Series S  (recommended · 8 GB VRAM)"), "series-s"),
            (T("Xbox Series X  (mais pesado · 12 GB+ VRAM)", "Xbox Series X  (heavier · 12 GB+ VRAM)"), "series-x"));
        _res = Row(_perfList, _perf, T("Resolução", "Resolution"), T("Resolução interna do console (no Series S fica fixa em 1080p).", "Console render resolution (locked to 1080p on Series S)."), ref y, [],
            (T("1440p nativo", "1440p native"), "1440"), ("1080p → 1440p", "1080to1440"), ("4K  (3840 x 2160)", "4k"),
            (T("1080p  (padrão do Series S)", "1080p  (Series S default)"), SeriesSRes));
        // Series S: the picture is 1080p, the scene's size follows DLSS/FSR; nothing to pick here.
        _console.ValueChanged += (_, _) => MatchResToConsole();
        _dlss = Row(_perfList, _perf, Gpu.FsrInstead ? "AMD FSR 4 / 3.1" : "NVIDIA DLSS", T("Upscaling inteligente de imagem e economia de VRAM.", "Smart image upscaling and VRAM savings."), ref y, [],
            (T("DLAA  (melhor imagem)", "DLAA  (best picture)"), "dlaa"), (T("Qualidade", "Quality"), "quality"), (T("Equilibrado", "Balanced"), "balanced"),
            (T("Desempenho  (recomendado · menos VRAM)", "Performance  (recommended · less VRAM)"), "performance"), (T("Desligado  (upscaler do jogo)", "Off  (game's upscaler)"), "off"));
        _fg = Row(_perfList, _perf, T("Geração de quadros", "Frame generation"), T("Multiplica a fluidez visual na tela (2x recomendado).", "Multiplies visual fluidity on screen (2x recommended)."), ref y, [],
            (T("Desligada  (menos VRAM e latência)", "Off  (less VRAM and lag)"), "0"),
            (T("2x  (recomendado · ~1,5 GB VRAM)", "2x  (recommended · ~1.5 GB VRAM)"), "2"),
            (T("3x  (RTX 50 · mais latência)", "3x  (RTX 50 · more lag)"), "3"),
            (T("4x  (RTX 50 · folga de VRAM)", "4x  (RTX 50 · spare VRAM)"), "4"));
        _fgType = Row(_perfList, _perf, T("Tipo de geração", "Frame generation type"), T("Motor usado pela geração de quadros.", "Engine used for frame generation."), ref y, [],
            (T("Automático", "Automatic"), "auto"), ("NVIDIA DLSS", "dlss"), (T("AMD FSR 3  (só 2x)", "AMD FSR 3  (2x only)"), "fsr"));
        _fps = Row(_perfList, _perf, T("Limite de FPS", "FPS cap"), T("Trava de quadros por segundo.", "Frames per second cap."), ref y, [],
            (T("Sem limite  (recomendado)", "No cap  (recommended)"), "1000"), ("60 FPS", "60"), (T("30 FPS  (original do jogo)", "30 FPS  (game's own)"), "30"));
        Section(_perfList, T("TEXTURAS E MEMÓRIA", "TEXTURES AND MEMORY"), ref y);
        _tex = Row(_perfList, _perf, T("Texturas", "Textures"), T("Em placas de 8 GB use Média para evitar crash por falta de VRAM.", "On 8 GB cards use Medium to avoid out-of-VRAM crashes."), ref y, [],
            (T("Alta  (10 GB+ VRAM)", "High  (10 GB+ VRAM)"), "high"),
            (T("Média  (recomendado em 8 GB)", "Medium  (recommended on 8 GB)"), "medium"),
            (T("Baixa  (não recomendado)", "Low  (not recommended)"), "low"));
        Section(_perfList, T("CORREÇÕES E CONTROLES", "FIXES AND CONTROLS"), ref y);
        _faces = Row(_perfList, _perf, T("Corrigir rostos", "Fix faces"), T("Mantém rostos no lugar certo (um pouco mais pesado na CPU).", "Keeps faces in place (slightly heavier on CPU)."), ref y, [],
            (T("Desligado", "Off"), "off"), (T("Ligado", "On"), "on"));
        _water = Row(_perfList, _perf, T("Luz da água", "Water light"), T("Recomendado ligado; desligue só se aparecerem blocos pretos.", "Recommended on; turn off only if black blocks appear."), ref y, [],
            (T("Ligada", "On"), "on"), (T("Desligada", "Off"), "off"));
        _mnk = Row(_perfList, _perf, T("Teclado e mouse", "Keyboard and mouse"), T("Habilita jogar com teclado e mouse além do controle.", "Enables playing with keyboard and mouse in addition to controller."), ref y, [],
            (T("Ligado", "On"), "on"), (T("Desligado", "Off"), "off"));
        _preload = Row(_perfList, _perf, T("Preparar shaders", "Prepare shaders"), T("Quando compilar shaders antes de abrir o jogo.", "When to pre-compile shaders before opening the game."), ref y, [],
            (T("Automático  (só na 1ª vez)", "Automatic  (first time only)"), "auto"),
            (T("Sempre antes de abrir", "Always before opening"), "always"), (T("Nunca", "Never"), "never"));
        var tip = new Caption(8.6f, FontStyle.Regular, Theme.Muted)
        {
            Left = 4, Top = y + 8, Width = 860, Height = 64,
            Text = Gpu.DlssPossible
                ? T("As opções valem no próximo JOGAR (que salva automaticamente). O gargalo principal é o processador; baixar a resolução reduz VRAM mas muda pouco o FPS.", "Options apply on next PLAY (auto-saved). The main bottleneck is the CPU; lowering resolution saves VRAM with modest FPS impact.")
                : T($"{Gpu.Main}: upscale via AMD FSR 4 / 3.1 e geração de quadros FSR 3 (2x).", $"{Gpu.Main}: upscaling via AMD FSR 4 / 3.1 and FSR 3 frame generation (2x).")
        };
        _perfList.Controls.Add(tip);
        if (!Gpu.DlssPossible) { _fgType.Enabled = false; }
        _perfList.ResumeLayout();
        LayoutSettingList(_perfList, _perfScroll.Width - 18);
        _perfScroll.SyncContentHeight();
    }

    private void BuildGraphics()
    {
        _gfxCard.Controls.AddRange([_gfxTitle, _gfxNote, _gfxSave, _gfxScroll]);
        _gfxSave.BringToFront();
        _gfxCard.Controls.AddRange(_presets);
        for (int i = 0; i < _presets.Length; i++) { int n = i; _presets[i].Click += (_, _) => Preset(n); }
        _gfxSave.Click += (_, _) => SaveOptions(true);
        Add(2, _gfxCard);
    }

    private void BuildGraphicsRows()
    {
        _gfxList.SuspendLayout();
        _gfxList.Controls.Clear();
        _gfx.Clear();
        int y = 4;
        (string, string) C(string text, string value, string note = "") => (note.Length == 0 ? text : $"{text}  ({note})", value);
        string orig = T("original", "original"), max = T("máximo FPS", "max FPS"), heavy = T("mais pesado", "heavier"), light = T("mais leve", "lighter");
        string on = T("Ligado", "On"), off = T("Desligado", "Off"), onF = T("Ligadas", "On"), offF = T("Desligadas", "Off");
        // The game's own value on the console (settings.xml as the game makes it) and the pick for FPS.
        string rec = T("original do console, recomendado", "console's original, recommended");
        Section(_gfxList, T("DISTÂNCIA E DETALHE  ·  o que mais pesa no processador", "DISTANCE AND DETAIL  ·  what loads the CPU the most"), ref y);
        Row(_gfxList, _gfx, T("Distância de detalhe", "Level of detail distance"), ref y, ["lodScale"],
            C("0,50", "0.500000", T("máximo FPS; prédios e carros simples mais perto", "max FPS; simple buildings and cars closer")), C("0,60", "0.600000"),
            C("0,75", "0.750000", rec), C("0,85", "0.850000"), C("1,00", "1.000000", T("mais pesado: mais objetos para o processador", "heavier: more objects for the CPU")), C("1,25", "1.250000", heavy));
        Row(_gfxList, _gfx, T("Corte de objetos pequenos", "Small object culling"), ref y, ["smallCullThreshold"],
            C("1,0", "1.000000", T("mais pesado: desenha objetos pequenos de longe", "heavier: draws small objects far away")), C("1,5", "1.500000", rec), C("2,0", "2.000000"), C("3,0", "3.000000", max));
        Row(_gfxList, _gfx, T("Grama", "Grass"), ref y, ["grassLod"],
            C("0,3", "0.300000", max), C("0,5", "0.500000", rec), C("0,8", "0.800000", heavy), C("1,0", "1.000000"));
        Row(_gfxList, _gfx, T("Árvores com tesselação", "Tree tessellation"), ref y, ["treeTessellationEnabled"],
            C(off, "false", orig), C(on, "true", heavy));
        Row(_gfxList, _gfx, T("Danos nos veículos", "Vehicle damage"), ref y, ["damageModelsEnabled"],
            C(on, "true", orig), C(off, "false", light));
        Row(_gfxList, _gfx, T("Resolução de decalques", "Decal resolution"), ref y, ["decorationResolutionShift"],
            C(T("Alta", "High"), "0"), C(T("Média", "Medium"), "1", orig), C(T("Baixa", "Low"), "2", light));
        Section(_gfxList, T("SOMBRAS E EFEITOS", "SHADOWS AND EFFECTS"), ref y);
        Row(_gfxList, _gfx, T("Sombras de partículas", "Particle shadows"), ref y, ["shadowParticleShadows"],
            C(onF, "true", heavy), C(offF, "false", rec));
        Row(_gfxList, _gfx, T("Sombras longas", "Long shadows"), ref y, ["shadowLongShadows"],
            C(offF, "false", orig), C(onF, "true", heavy));
        Row(_gfxList, _gfx, T("Sombras de vidro colorido", "Tinted glass shadows"), ref y, ["shadowAlphaTintedShadows"],
            C(offF, "false", orig), C(onF, "true"));
        Row(_gfxList, _gfx, T("Oclusão de ambiente (amostras)", "Ambient occlusion (samples)"), ref y, ["ssroSampleCount"],
            C("1", "1", light), C("2", "2", orig), C("4", "4", heavy));
        Row(_gfxList, _gfx, T("Volumetria sem limite", "Unclamped volumetrics"), ref y, ["volumetricsRaymarchResolutionUnclamped"],
            C(T("Desligada", "Off"), "false", orig), C(T("Ligada", "On"), "true", heavy));
        Row(_gfxList, _gfx, T("Reflexos de lente", "Lens flares"), ref y, ["lensFlaresScreenResDivExponent"],
            C(T("Resolução cheia", "Full resolution"), "1"), C(T("Metade", "Half"), "2", orig), C(T("Um quarto", "Quarter"), "3", light));
        Row(_gfxList, _gfx, T("Desfoque de movimento", "Motion blur"), ref y, ["motionBlur"],
            C(on, "true", orig), C(off, "false"));
        Section(_gfxList, T("IMAGEM", "PICTURE"), ref y);
        Row(_gfxList, _gfx, T("Filtro anisotrópico", "Anisotropic filtering"), ref y, ["anisotropicFiltering"],
            C(off, "0", orig), C("2x", "2"), C("4x", "4"), C("8x", "8"), C("16x", "16"));
        Row(_gfxList, _gfx, T("Nitidez", "Sharpening"), ref y, ["sharpenEnabled"],
            C(T("Ligada", "On"), "true", orig), C(T("Desligada", "Off"), "false"));
        Row(_gfxList, _gfx, T("Intensidade da nitidez", "Sharpening strength"), ref y, ["sharpenIntensity"],
            C("0,5", "0.500000"), C("1,0", "1.000000", orig), C("1,5", "1.500000"));
        Row(_gfxList, _gfx, T("Viés de mipmap das texturas", "Texture mip bias"), ref y, ["manualMipBias"],
            C("-1,5", "-1.500000", T("original, mais nítido", "original, sharper")), C("-1,0", "-1.000000"), C("-0,5", "-0.500000"), C("0", "0.000000", light));
        Section(_gfxList, T("ÁGUA E TEXTURAS", "WATER AND TEXTURES"), ref y);
        Row(_gfxList, _gfx, T("Reflexo na água", "Water reflection"), ref y, ["waterReflectionResX", "waterReflectionResY"],
            C("256 x 128", "256,128", light), C("512 x 256", "512,256", orig), C("1024 x 512", "1024,512", heavy));
        Row(_gfxList, _gfx, T("Reflexo da água na tela", "Screen-space water reflection"), ref y, ["waterReflectionSSR"],
            C(on, "true", orig), C(off, "false"));
        Row(_gfxList, _gfx, T("Texturas melhoradas por frame", "Texture upgrades per frame"), ref y, ["maxTexUpgradesPerFrame"],
            C("5", "5", orig), C("10", "10", T("chegam mais rápido nas cenas, usa mais VRAM", "arrive faster in scenes, uses more VRAM")), C("20", "20", T("só com folga de VRAM", "only with spare VRAM")));
        _gfxList.ResumeLayout();
        LayoutSettingList(_gfxList, _gfxScroll.Width - 18);
        _gfxScroll.SyncContentHeight();
    }

    /// <summary>The game's own settings file (storage\settings\settings.xml under the title's data folder).</summary>
    private static string? GameSettingsFile()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bravice", "data");
        if (!Directory.Exists(data)) return null;
        foreach (var title in Directory.GetDirectories(data))
        {
            var f = Path.Combine(title, "storage", "settings", "settings.xml");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    private static string? ReadXmlValue(string xml, string key)
    {
        var m = Regex.Match(xml, "<" + key + " value=\"([^\"]*)\" />");
        return m.Success ? m.Groups[1].Value : null;
    }

    private string? PortSettingsFile => FindRepositoryRoot() is { } root ? Compat.SettingsIn(root) : null;

    private Dictionary<string, string> ReadPortSettings()
    {
        var map = new Dictionary<string, string>();
        var f = PortSettingsFile;
        if (f == null || !File.Exists(f)) return map;
        foreach (var line in File.ReadAllLines(f))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && line.TrimStart().StartsWith("BRAVICE_")) map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return map;
    }

    /// <summary>What the boxes show: the game entry, the port's bravice-settings.txt, the game's settings.xml.</summary>
    /// <summary>
    /// The choices the F1 menu saved to bravice-settings.txt after BRA VIce last wrote it (console,
    /// DLSS/FSR, frame generation and its type) into the game entry: PLAY passed the entry's own as
    /// switches, which the play script takes over the file, so frame generation turned on in F1 was
    /// off again at the next PLAY (players on AMD and NVIDIA, 2026-12-01). Whether anything was taken.
    /// </summary>
    private bool AdoptMenuChoices()
    {
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        var f = PortSettingsFile;
        if (game == null || f == null || !File.Exists(f) || _settings.MenuWrittenUtc is not { } written) return false;
        // (Some file systems keep times to 2 s.)
        if (File.GetLastWriteTimeUtc(f) <= written.AddSeconds(2)) return false;
        var saved = ReadPortSettings();
        bool changed = false;
        if (saved.TryGetValue("BRAVICE_MENU_CONSOLE", out var console) && console is "series-s" or "series-x" && console != game.ConsoleProfile)
        {
            game.ConsoleProfile = console;
            changed = true;
        }
        if (saved.TryGetValue("BRAVICE_MENU_DLSS", out var dlss) && dlss is "off" or "dlaa" or "quality" or "balanced" or "performance" && dlss != game.DlssMode)
        {
            game.DlssMode = dlss;
            changed = true;
        }
        if (saved.TryGetValue("BRAVICE_MENU_FRAMEGEN", out var fg) && int.TryParse(fg, out int times) && times is 0 or (>= 2 and <= 6))
        {
            bool on = times > 0;
            if (on != game.FrameGeneration || (on && times != game.FrameGenerationMultiplier))
            {
                game.FrameGeneration = on;
                if (on) game.FrameGenerationMultiplier = times;
                changed = true;
            }
        }
        if (saved.TryGetValue("BRAVICE_MENU_FG_TYPE", out var type) && type is "auto" or "dlss" or "fsr" && type != game.FrameGenerationType)
        {
            game.FrameGenerationType = type;
            changed = true;
        }
        // Taken (or found the same): written again by the next SaveOptions.
        _settings.MenuWrittenUtc = File.GetLastWriteTimeUtc(f);
        Save();
        return changed;
    }

    private void LoadOptions()
    {
        var game = _selected?.IsMatport == true ? _selected : _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (_console == null) return;
        AdoptMenuChoices();
        var saved = ReadPortSettings();
        string Get(string k, string d) => saved.TryGetValue(k, out var v) ? v : d;
        _console.Select(game?.ConsoleProfile ?? "series-s");
        _xRes = Get("BRAVICE_MENU_RES", "1440");
        _res!.Select(Get("BRAVICE_MENU_RES", "1440"));
        MatchResToConsole();
        _dlss!.Select(game?.DlssMode ?? "performance");
        _fg!.Select(game?.FrameGeneration == true ? (Gpu.DlssPossible ? Math.Clamp(game.FrameGenerationMultiplier, 2, 4).ToString() : "2") : "0");
        _fgType!.Select(game?.FrameGenerationType ?? "auto");
        _fps!.Select(Get("BRAVICE_MENU_FPS", "1000") is "60" or "30" ? Get("BRAVICE_MENU_FPS", "1000") : "1000");
        _tex!.Select(Get("BRAVICE_LEVELS_ON_DEMAND", "") == "1" ? "low" : Get("BRAVICE_TEXTURE_ROOM_PERCENT", "") == "75" ? "medium" : "high");
        _faces!.Select(Get("BRAVICE_LEAVE_OUT", "") == HeatHazeOnly ? "on" : "off");
        _water!.Select(Get("BRAVICE_WATER_LIGHT", "") == "0" ? "off" : "on");
        _mnk!.Select(Get("BRAVICE_MNK", "") == "1" ? "on" : "off");
        _preload!.Select(_settings.PreloadMode is "always" or "never" ? _settings.PreloadMode : "auto");

        var xmlFile = GameSettingsFile();
        if (xmlFile == null)
        {
            _gfxNote.Text = T("O arquivo de opções do jogo aparece depois da primeira vez que o jogo abre.", "The game's options file appears after the game's first start.");
            foreach (var r in _gfx) r.Enabled = false;
            // No file yet: the game makes it with its own values, so only the textures' default is left to set.
            ApplyFpsDefaultsOnce();
            return;
        }
        string xml = File.ReadAllText(xmlFile);
        foreach (var r in _gfx)
        {
            var vals = r.Keys.Select(k => ReadXmlValue(xml, k)).ToArray();
            if (vals.Any(v => v == null)) { r.Enabled = false; continue; }
            r.Enabled = true;
            r.Select(string.Join(",", vals));
        }
        _gfxNote.Text = T("Arquivo: ", "File: ") + xmlFile;
        ApplyFpsDefaultsOnce();
    }

    private bool _applyingDefaults;

    /// <summary>
    /// Round 1 of the FPS defaults (logs of 2026-12-01, RTX 5060 8 GB, Ryzen 5 3600), put over the options once.
    /// Only a value that still holds an old default changes; whatever the user picked stays as they left it.
    /// - Four of the game's rows: earlier launchers showed and wrote heavier values as "original" (lodScale 1.0,
    ///   small objects 1.0, grass 0.8, particle shadows on). The game's own file has 0.75, 1.5, 0.5 and off, which
    ///   draw fewer objects: less work for the processor, the limit of this port.
    /// - Textures: on cards under 10 GB, High (the old default) becomes Medium. High filled 7.2 GB of an 8 GB card,
    ///   DLSS ran out of memory and the game closed with 0x80070057 a few minutes in.
    /// </summary>
    private void ApplyFpsDefaultsOnce()
    {
        if (_settings.FpsDefaults >= 1 || _applyingDefaults) return;
        if (RuntimeProcesses().Length > 0) return;   // the game writes its file on quitting: next time
        _applyingDefaults = true;
        try
        {
            var oldDefault = new Dictionary<string, (string Old, string New)>
            {
                ["lodScale"] = ("1.000000", "0.750000"),
                ["smallCullThreshold"] = ("1.000000", "1.500000"),
                ["grassLod"] = ("0.800000", "0.500000"),
                ["shadowParticleShadows"] = ("true", "false"),
            };
            foreach (var r in _gfx)
                if (r.Enabled && oldDefault.TryGetValue(r.Keys[0], out var d) && r.Value == d.Old) r.Select(d.New);
            if (Gpu.SmallCard && _tex?.Value == "high") _tex.Select("medium");
            SaveOptions(false);
            _settings.FpsDefaults = 1;
            Save();
        }
        catch { }
        finally { _applyingDefaults = false; }
    }

    /// <summary>Máximo FPS / Equilibrado / Qualidade / Original, by the first key of each row.</summary>
    private void Preset(int n)
    {
        var sets = new[]
        {
            new Dictionary<string, string> {
                ["lodScale"] = "0.500000", ["smallCullThreshold"] = "3.000000", ["grassLod"] = "0.300000", ["treeTessellationEnabled"] = "false",
                ["damageModelsEnabled"] = "false", ["decorationResolutionShift"] = "2", ["shadowParticleShadows"] = "false", ["shadowLongShadows"] = "false",
                ["shadowAlphaTintedShadows"] = "false", ["ssroSampleCount"] = "1", ["volumetricsRaymarchResolutionUnclamped"] = "false",
                ["lensFlaresScreenResDivExponent"] = "3", ["motionBlur"] = "false", ["waterReflectionResX"] = "256,128", ["waterReflectionSSR"] = "false",
            },
            new Dictionary<string, string> {
                ["lodScale"] = "0.750000", ["smallCullThreshold"] = "1.500000", ["grassLod"] = "0.500000", ["treeTessellationEnabled"] = "false",
                ["damageModelsEnabled"] = "true", ["decorationResolutionShift"] = "1", ["shadowParticleShadows"] = "false", ["shadowLongShadows"] = "false",
                ["ssroSampleCount"] = "2", ["lensFlaresScreenResDivExponent"] = "2", ["motionBlur"] = "true", ["waterReflectionResX"] = "512,256",
                ["waterReflectionSSR"] = "true", ["anisotropicFiltering"] = "8",
            },
            new Dictionary<string, string> {
                ["lodScale"] = "1.000000", ["smallCullThreshold"] = "1.000000", ["grassLod"] = "1.000000", ["treeTessellationEnabled"] = "true",
                ["damageModelsEnabled"] = "true", ["decorationResolutionShift"] = "0", ["shadowParticleShadows"] = "true", ["shadowLongShadows"] = "true",
                ["shadowAlphaTintedShadows"] = "true", ["ssroSampleCount"] = "4", ["lensFlaresScreenResDivExponent"] = "1", ["motionBlur"] = "true",
                ["waterReflectionResX"] = "1024,512", ["waterReflectionSSR"] = "true", ["anisotropicFiltering"] = "16", ["maxTexUpgradesPerFrame"] = "10",
            },
            new Dictionary<string, string> {
                // The game's own file as it makes it (settings.xml.bak-matport-original).
                ["lodScale"] = "0.750000", ["smallCullThreshold"] = "1.500000", ["grassLod"] = "0.500000", ["treeTessellationEnabled"] = "false",
                ["damageModelsEnabled"] = "true", ["decorationResolutionShift"] = "1", ["shadowParticleShadows"] = "false", ["shadowLongShadows"] = "false",
                ["shadowAlphaTintedShadows"] = "false", ["ssroSampleCount"] = "2", ["volumetricsRaymarchResolutionUnclamped"] = "false",
                ["lensFlaresScreenResDivExponent"] = "2", ["motionBlur"] = "true", ["anisotropicFiltering"] = "0", ["sharpenEnabled"] = "true",
                ["sharpenIntensity"] = "1.000000", ["manualMipBias"] = "-1.500000", ["waterReflectionResX"] = "512,256", ["waterReflectionSSR"] = "true",
                ["maxTexUpgradesPerFrame"] = "5",
            },
        };
        for (int i = 0; i < _presets.Length; i++) { _presets[i].Active = i == n; _presets[i].Invalidate(); }
        foreach (var r in _gfx)
            if (r.Enabled && sets[n].TryGetValue(r.Keys[0], out var v)) r.Select(v);
        _gfxNote.Text = T("Predefinição escolhida. Clique em SALVAR, ou em JOGAR, que salva antes de abrir.", "Preset picked. Click SAVE, or PLAY, which saves before opening.");
    }

    /// <summary>The boxes into the game entry, the port's bravice-settings.txt and the game's settings.xml.</summary>
    private void SaveOptions(bool tell)
    {
        if (_console?.Value == null) return;
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (game != null)
        {
            game.ConsoleProfile = _console.Value ?? game.ConsoleProfile;
            if (Gpu.UpscalePossible)
            {
                game.DlssMode = _dlss!.Value ?? game.DlssMode;
                var fg = _fg!.Value ?? "0";
                game.FrameGeneration = fg != "0";
                if (fg != "0") game.FrameGenerationMultiplier = int.Parse(fg);
                game.FrameGenerationType = _fgType!.Value ?? game.FrameGenerationType;
            }
        }
        _settings.PreloadMode = _preload!.Value ?? "auto";
        Save();
        var problems = new List<string>();
        try
        {
            var f = PortSettingsFile;
            if (f != null)
            {
                var lines = new List<string>();
                if (File.Exists(f))
                    foreach (var line in File.ReadAllLines(f))
                    {
                        int eq = line.IndexOf('=');
                        string key = eq > 0 ? line[..eq].Trim() : "";
                        if (!Owned.Contains(key)) lines.Add(line);
                    }
                if (lines.Count == 0) lines.Add("# Saved by the F1 menu and by BRA VIce; applied over the play settings at every start (an empty value: unset).");
                lines.Add("BRAVICE_MENU_RES=" + (_res!.Value is { } r && r != SeriesSRes ? r : _xRes));
                lines.Add("BRAVICE_MENU_FPS=" + (_fps!.Value ?? "1000"));
                if (game != null)
                {
                    lines.Add("BRAVICE_MENU_CONSOLE=" + game.ConsoleProfile);
                    lines.Add("BRAVICE_MENU_DLSS=" + game.DlssMode);
                    lines.Add("BRAVICE_MENU_FRAMEGEN=" + (game.FrameGeneration ? (Gpu.DlssPossible ? game.FrameGenerationMultiplier : 2).ToString() : "0"));
                    lines.Add("BRAVICE_MENU_FG_TYPE=" + game.FrameGenerationType);
                }
                // Textures. High: the play script's own share of the card. Medium: 75 %. Low: 70 % and only
                // the levels that are drawn get memory.
                if (_tex!.Value == "medium") lines.Add("BRAVICE_TEXTURE_ROOM_PERCENT=75");
                if (_tex.Value == "low") { lines.Add("BRAVICE_TEXTURE_ROOM_PERCENT=70"); lines.Add("BRAVICE_LEVELS_ON_DEMAND=1"); }
                if (_mnk!.Value == "on") lines.Add("BRAVICE_MNK=1");
                if (_faces!.Value == "on") lines.Add("BRAVICE_LEAVE_OUT=" + HeatHazeOnly);
                if (_water!.Value == "off") lines.Add("BRAVICE_WATER_LIGHT=0");
                File.WriteAllLines(f, lines);
                _settings.MenuWrittenUtc = File.GetLastWriteTimeUtc(f);
                Save();
            }
        }
        catch (Exception e) { problems.Add(e.Message); }

        var xmlFile = GameSettingsFile();
        if (xmlFile != null && _gfx.Count > 0)
        {
            if (RuntimeProcesses().Length > 0) problems.Add(T("feche o jogo primeiro: ele grava as opções dele ao sair", "close the game first: it writes its options when it quits"));
            else
                try
                {
                    string bak = xmlFile + ".bak-matport-original";
                    if (!File.Exists(bak)) File.Copy(xmlFile, bak);
                    string xml = File.ReadAllText(xmlFile);
                    foreach (var r in _gfx)
                    {
                        if (!r.Enabled || r.Value == null) continue;
                        var vals = r.Value.Split(',');
                        for (int i = 0; i < r.Keys.Length && i < vals.Length; i++)
                            xml = Regex.Replace(xml, "<" + r.Keys[i] + " value=\"[^\"]*\" />", "<" + r.Keys[i] + " value=\"" + vals[i] + "\" />");
                    }
                    File.WriteAllText(xmlFile, xml);
                }
                catch (Exception e) { problems.Add(e.Message); }
        }
        if (tell)
            MessageBox.Show(this, problems.Count == 0
                ? T("Opções salvas. Valem na próxima vez que o jogo abrir.", "Options saved. They apply the next time the game opens.")
                : T("Nem tudo foi salvo:\n", "Not everything was saved:\n") + string.Join("\n", problems), "BRA VIce");
        RefreshHome();
    }

    /// <summary>Every pipeline earlier runs drew with, made ahead in its own window (the old launcher's COMPILAR SHADERS).</summary>
    private void Warm()
    {
        var root = FindRepositoryRoot();
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (root == null || game == null) { Setup(false); return; }
        if (MessageBox.Show(this, T(
                "Compilar agora os shaders que o jogo já usou?\n\nPode levar de alguns minutos a mais de 1 hora e usa quase todo o processador: não jogue enquanto roda. Só precisa ser feito de novo depois de atualizar o jogo, o driver ou o port. Pode fechar a janela no meio: o que já foi feito fica guardado.",
                "Compile the shaders the game has used now?\n\nIt can take from a few minutes to over an hour and uses almost all of the CPU: do not play meanwhile. Only needed again after updating the game, the driver or the port. You can close the window midway: what is done is kept."),
                "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        SaveOptions(false);
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = root };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(Path.Combine(root, "scripts", "play-foxhound.ps1"));
        psi.ArgumentList.Add("-Exe"); psi.ArgumentList.Add(game.ExecutablePath);
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        psi.ArgumentList.Add("-Dlss"); psi.ArgumentList.Add(game.DlssMode);
        psi.ArgumentList.Add("-Warm");
        try { Process.Start(psi); }
        catch (Exception e) { MessageBox.Show(this, e.Message, "BRA VIce"); }
    }

    // ---- library ------------------------------------------------------------------------------

    private void BuildLibrary()
    {
        _searchBox.Controls.Add(_search);
        _searchBox.Paint += (_, e) =>
        {
            var g = e.Graphics;
            Theme.Smooth(g);
            using var pen = new Pen(Theme.Muted, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float cy = _searchBox.Height * 0.5f;
            g.DrawEllipse(pen, 13f, cy - 6f, 10f, 10f);
            g.DrawLine(pen, 21.5f, cy + 2.5f, 25.5f, cy + 6.5f);
        };
        _libCard.Controls.AddRange([_libTitle, _libNote, _searchBox, _add, _favorite, _remove, _editGame, _gridScroll]);
        foreach (var b in new Control[] { _add, _favorite, _remove, _editGame }) b.BringToFront();
        _search.TextChanged += (_, _) => RefreshGames();
        _add.Click += (_, _) => AddGame();
        _favorite.Click += (_, _) => ToggleFavorite();
        _remove.Click += (_, _) => RemoveSelected();
        _editGame.Click += (_, _) => EditSelected();
        Add(3, _libCard);
    }

    private void RefreshGames()
    {
        var filter = _search.Text.Trim();
        _grid.SuspendLayout();
        var old = _grid.Controls.Cast<Control>().ToList();
        _grid.Controls.Clear();
        foreach (var c in old) c.Dispose();
        foreach (var game in _settings.Games
                     .Where(g => filter.Length == 0 || g.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(g => g.IsMatport).ThenByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayedUtc))
        {
            var card = new GameCard(game) { Picked = ReferenceEquals(game, _selected) };
            card.Click += (_, _) => Select(game);
            card.DoubleClick += (_, _) => { Select(game); ShowPage(0); };
            _grid.Controls.Add(card);
        }
        _grid.ResumeLayout();
        _gridScroll.SyncContentHeight();
        UpdateLibraryButtons();
    }

    private void UpdateLibraryButtons()
    {
        bool has = _selected != null;
        _favorite.Enabled = _remove.Enabled = _editGame.Enabled = has;
        _favorite.Ink = _selected?.Favorite == true ? Theme.Orange : Theme.Text;
        _favorite.Text = _selected?.Favorite == true ? T("Favorito", "Favourite") : T("Favoritar", "Favourite");
        _favorite.Invalidate();
    }

    private void Select(GameEntry game)
    {
        _selected = game;
        foreach (var c in _grid.Controls.OfType<GameCard>()) { c.Picked = ReferenceEquals(c.Game, game); c.Invalidate(); }
        UpdateLibraryButtons();
        RefreshHome();
    }

    // ---- tools and help -----------------------------------------------------------------------

    private void Tool(string tablerIcon, Color accent, Action click)
    {
        var tile = new ActionTile { IconName = tablerIcon, IconAccent = accent, Size = new Size(420, 72) };
        tile.Click += (_, _) => click();
        _toolTiles.Add(tile);
        _toolsList.Controls.Add(tile);
    }

    private void BuildTools()
    {
        _toolsInfoCard.Controls.Add(_toolsNote);
        _toolsCard.Controls.AddRange([_toolsTitle, _toolsSub, _toolsInfoCard, _toolsScroll]);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Tool("folder", Theme.Orange, () => { if (ChooseMatportRepository(quiet: false)) RefreshHome(); });
        Tool("device-gamepad-2", Theme.Pink, () => PickGameExecutable());
        Tool("database", Theme.Cyan, ChoosePipelinesFolder);
        Tool("photo", Theme.Purple, () =>
        {
            var dir = Path.Combine(local, "MatportVI", "backgrounds");
            Directory.CreateDirectory(dir);
            OpenFolder(dir);
        });
        Tool("download", Theme.Green, () => RunDependencyScript("Get-NVIDIA-DLSS.cmd"));
        Tool("download", Theme.Red, () => RunDependencyScript("Get-AMD-FSR.cmd"));
        Tool("file-text", Theme.Cyan, () => OpenFolder(Path.Combine(local, "bravice", "logs")));
        Tool("device-floppy", Theme.Orange, () => OpenFolder(Path.Combine(local, "bravice", "data", "7952987A", "saves")));
        Tool("sparkles", Theme.Pink, () => _stage.Reload());
        Tool("wand", Theme.Purple, () => Setup(true));
        Add(4, _toolsCard);
    }

    private void BuildHelp()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _helpGuideCard.Controls.Add(_helpNote);
        _helpPix.Tint = Color.FromArgb(255, 24, 28, 39);
        _helpCard.Controls.AddRange([_helpTitle, _helpSub, _helpGuideCard, _helpPix, _helpLogsTile, _helpGitHubTile]);
        _helpPixQr.Image = Pix.Qr();
        _helpPix.Controls.AddRange([_helpPixQr, _helpPixTitle, _helpPixNote, _helpPixCopy]);
        _helpPixCopy.Font = Theme.Ui(9.5f, FontStyle.Bold);
        _helpPixCopy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Pix.Payload); } catch { return; }
            _helpPixCopy.Text = T("Copiado!", "Copied!");
            var back = new System.Windows.Forms.Timer { Interval = 2000 };
            back.Tick += (_, _) => { back.Stop(); back.Dispose(); _helpPixCopy.Text = T("Copiar Pix", "Copy Pix"); };
            back.Start();
        };
        _helpLogsTile.Click += (_, _) => OpenFolder(Path.Combine(local, "bravice", "logs"));
        _helpGitHubTile.Click += (_, _) => OpenUrl(ProjectUrl);
        Add(5, _helpCard);
    }

    private void ApplyLanguage()
    {
        _homeTab.Text = T("Início", "Home");
        _settingsBar.SetTabs(
            ("bolt", T("Desempenho", "Performance")),
            ("palette", T("Gráficos", "Graphics")),
            ("layout-grid", T("Biblioteca", "Library")),
            ("tool", T("Ferramentas", "Tools")),
            ("help-circle", T("Ajuda", "Help")));
        _settingsBtn.Text = T("Ajustar FPS e Gráficos", "Tune FPS & Graphics");
        _seriesX.Text = "Series X"; _seriesS.Text = "Series S";
        _setupHeading.Text = T("CONFIGURAÇÃO RÁPIDA", "QUICK SETUP");
        _profileHint.Text = T("Series X: maior qualidade (12 GB+)  ·  Series S: mais leve (8 GB)", "Series X: higher quality (12 GB+)  ·  Series S: lighter (8 GB)");
        _modMenu.Text = T("Ativar Mod Menu no jogo (tecla F11)", "Enable in-game Mod Menu (F11 key)");
        _statusHeading.Text = T("STATUS DO SISTEMA", "SYSTEM STATUS");
        _projectHeading.Text = T("PROJETO & ATALHOS", "PROJECT & SHORTCUTS");
        _projectNote.Text = T("Atualize o port em 1 clique ou acesse o GitHub.", "Update the port in 1 click or visit GitHub.");
        _keysHeading.Text = T("ATALHOS NO JOGO", "IN-GAME SHORTCUTS");
        _keysBody.Text = T("F1   ·  Menu de configurações\nF3   ·  Contador de FPS\nF11  ·  Mod Menu (se ativado)", "F1   ·  Settings menu\nF3   ·  FPS counter\nF11  ·  Mod Menu (if enabled)");
        _updates.Text = T("Atualizar", "Update");
        _pixTitle.Text = T("Ajude o projeto", "Support the project");
        _pixNote.Text = T("Escaneie o QR Code ou copie o código Pix abaixo.", "Scan the QR code or copy the Pix code below.");
        _pixCopy.Text = T("Copiar Pix", "Copy Pix");
        _github.Text = "GitHub";
        _helpPixTitle.Text = _pixTitle.Text;
        _helpPixNote.Text = _pixNote.Text;
        _helpPixCopy.Text = _pixCopy.Text;
        string[] keys = [T("Placa de vídeo", "Graphics card"), "Runtime", "Shaders", T("Versão", "Version")];
        for (int i = 0; i < 4; i++) _statusKey[i].Text = keys[i];
        _perfTitle.Text = T("Desempenho", "Performance");
        _perfNote.Text = T("Opções do port: imagem, texturas, correções e controles. JOGAR salva antes de abrir.", "Port options: picture, textures, fixes and controls. PLAY saves before opening.");
        _perfSave.Text = T("Salvar", "Save");
        _warm.Text = T("Compilar shaders", "Compile shaders");
        _gfxTitle.Text = T("Gráficos do jogo", "Game graphics");
        (string Title, string Sub)[] presetMeta =
        [
            (T("Máximo FPS", "Max FPS"), T("Prioriza fluidez na CPU", "Prioritizes CPU fluidity")),
            (T("Equilibrado", "Balanced"), T("Melhor balanço visual", "Best visual balance")),
            (T("Qualidade", "Quality"), T("Detalhes e sombras altos", "High detail & shadows")),
            ("Original", T("Padrão do console", "Console default")),
        ];
        for (int i = 0; i < _presets.Length; i++)
        {
            _presets[i].Title = presetMeta[i].Title;
            _presets[i].Subtitle = presetMeta[i].Sub;
            _presets[i].Invalidate();
        }
        _gfxSave.Text = T("Salvar", "Save");
        _libTitle.Text = T("Sua biblioteca", "Your library");
        _libNote.Text = T("Gerencie seus jogos, capas e favoritos. Clique duas vezes para selecionar.", "Manage your games, covers and favorites. Double-click to select.");
        _search.PlaceholderText = T("Buscar jogos...", "Search games...");
        _add.Text = T("Adicionar jogo", "Add game");
        _remove.Text = T("Remover", "Remove");
        _editGame.Text = T("Editar", "Edit");
        _toolsTitle.Text = T("Ferramentas", "Tools");
        _toolsSub.Text = T("Caminhos do port, cache de pipelines, DLSS/FSR, logs e saves.", "Port paths, pipeline cache, DLSS/FSR, logs and saves.");
        (string Title, string Sub)[] toolMeta =
        [
            (T("Pasta do port", "Port folder"), T("Alterar o diretório raiz do BRA VIce", "Change the BRA VIce root folder")),
            (T("Executável do jogo", "Game executable"), T("Apontar para game_scarlett_master.exe", "Locate game_scarlett_master.exe")),
            (T("Pasta dos pipelines", "Pipelines folder"), T("Reutilizar cache de shaders entre versões", "Reuse shader cache across versions")),
            (T("Imagens de fundo", "Background images"), T("Abrir pasta local de artes personalizadas", "Open local custom artwork folder")),
            (T("Baixar NVIDIA DLSS", "Get NVIDIA DLSS"), T("Instalar DLLs oficiais do DLSS / Streamline", "Install official DLSS / Streamline DLLs")),
            (T("Baixar AMD FSR", "Get AMD FSR"), T("Instalar bibliotecas AMD FSR 3 / 4", "Install AMD FSR 3 / 4 libraries")),
            (T("Abrir logs", "Open logs"), T("Ver relatórios de execução e diagnóstico", "Inspect runtime and crash logs")),
            (T("Abrir saves", "Open saves"), T("Fazer backup dos seus arquivos de save", "Back up your game save files")),
            (T("Recarregar visual", "Reload backdrop"), T("Reiniciar animação de fundo do lançador", "Refresh launcher backdrop animation")),
            (T("Configurar de novo", "Set up again"), T("Executar assistente inicial passo a passo", "Run first-time setup wizard again")),
        ];
        for (int i = 0; i < _toolTiles.Count && i < toolMeta.Length; i++)
        {
            _toolTiles[i].Title = toolMeta[i].Title;
            _toolTiles[i].Subtitle = toolMeta[i].Sub;
            _toolTiles[i].Invalidate();
        }
        _toolsNote.Text = T(
            $"GPU: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()})\nPort: {FindRepositoryRoot() ?? "—"}\nPipelines: {PipelinesFolder}",
            $"GPU: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()})\nPort: {FindRepositoryRoot() ?? "—"}\nPipelines: {PipelinesFolder}");
        _helpTitle.Text = T("Ajuda & Guia Rápido", "Help & Quick Guide");
        _helpSub.Text = T("Tudo o que você precisa para rodar GTA VI no PC com estabilidade.", "Everything you need to run GTA VI on PC smoothly.");
        _helpLogsTile.Title = T("Abrir pasta de logs", "Open logs folder");
        _helpLogsTile.Subtitle = T("Envie o log mais recente ao reportar bugs", "Share the newest log when reporting issues");
        _helpGitHubTile.Title = T("Projeto no GitHub", "Project on GitHub");
        _helpGitHubTile.Subtitle = T("Acompanhe atualizações e código-fonte", "Follow updates and source code");
        _helpLogsTile.Invalidate();
        _helpGitHubTile.Invalidate();
        _helpNote.Text = T(
            "Na primeira vez, o BRA VIce pede a pasta do port e depois o game_scarlett_master.exe.\n\n" +
            "• Início: Series X ou S, mod menu e JOGAR. Um clique basta: o runtime é preparado antes e os shaders enquanto o jogo abre (barra em Shaders, contagem no canto do jogo), e só quando precisa.\n" +
            "• Desempenho: console, resolução, DLSS, geração de quadros, limite de FPS, texturas, rostos, luz da água, teclado e mouse, e COMPILAR SHADERS.\n" +
            "• Gráficos: as opções do próprio jogo, com Máximo FPS, Equilibrado, Qualidade e Original. O arquivo original fica guardado.\n" +
            "• No jogo: F1 opções, F3 FPS, F11 mod menu (se ligado). Enquanto o jogo roda, o lançador fica minimizado e parado para não pesar.\n\n" +
            "Problemas? Ferramentas → Abrir logs, e mande o log mais novo.",
            "On first start, BRA VIce asks for the port folder and then game_scarlett_master.exe.\n\n" +
            "• Home: Series X or S, mod menu and PLAY. One click is enough: the runtime is prepared first and the shaders while the game opens (bar under Shaders, a count in the game's corner), only when needed.\n" +
            "• Performance: console, resolution, DLSS, frame generation, FPS cap, textures, faces, water light, keyboard and mouse, and COMPILE SHADERS.\n" +
            "• Graphics: the game's own options, with Max FPS, Balanced, Quality and Original. The original file is kept.\n" +
            "• In game: F1 options, F3 FPS, F11 mod menu (if on). While the game runs, the launcher stays minimised and idle so it does not weigh on it.\n\n" +
            "Problems? Tools → Open logs, and send the newest log.");
        UpdateLanguageToggle();
        BuildPerformanceRows();
        BuildGraphicsRows();
        LoadOptions();
        UpdateLibraryButtons();
        LayoutAll();
        RefreshHome();
    }

    // ---- actions ------------------------------------------------------------------------------

    private void AddGame()
    {
        using var dialog = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", Title = T("Selecione o executável do jogo", "Select a game executable"), CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = Path.GetFullPath(dialog.FileName);
        if (Path.GetFileName(path).Equals("game_scarlett_master.exe", StringComparison.OrdinalIgnoreCase))
        {
            // The Matport entry: one, kept in step with game-path.txt.
            var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
            if (game != null) { game.ExecutablePath = path; game.WorkingDirectory = Path.GetDirectoryName(path) ?? ""; _selected = game; Save(); RefreshHome(); return; }
        }
        if (_settings.Games.Any(g => string.Equals(g.ExecutablePath, path, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, T("Este jogo já está na biblioteca.", "This game is already in your library."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var name = Path.GetFileNameWithoutExtension(path);
        bool matport = name.Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
        var entry = new GameEntry
        {
            Name = matport ? "GTA VI" : name,
            ExecutablePath = path,
            WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory,
            IsMatport = matport,
            ConsoleProfile = "series-s",
            DlssMode = "performance",
            FrameGeneration = matport && Gpu.DlssPossible,
        };
        _settings.Games.Add(entry);
        _selected = entry;
        Save(); RefreshGames(); ShowPage(0);
    }

    private void EditSelected()
    {
        var game = _selected;
        if (game == null) return;
        using var dialog = new GameEditForm(game, English);
        if (dialog.ShowDialog(this) == DialogResult.OK) { Save(); RefreshGames(); LoadOptions(); RefreshHome(); }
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
        // The play script of an earlier PLAY still runs: before the game, PLAY stops its preparation.
        if (ScriptRunning)
        {
            CancelPreparation();
            return;
        }
        var game = _selected;
        if (game == null) { Setup(false); return; }
        if (!File.Exists(game.ExecutablePath))
        {
            if (game.IsMatport) { if (!PickGameExecutable()) return; }
            else
            {
                MessageBox.Show(this, T("Executável não encontrado. Abra Editar e escolha o arquivo certo.", "Executable not found. Open Edit and pick the right file."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        try
        {
            if (game.IsMatport)
            {
                // A port folder older than this launcher runs its own, older play script: before v3.7.0
                // that opened the game at once and prepared the shaders beside it (stutter, missing
                // textures). Offered the update first; "No" plays with the folder as it is.
                if (PortOlderThanLauncher(InstalledVersion(), Version)
                    && MessageBox.Show(this, T(
                        $"A pasta do port é da versão {InstalledVersion()}, mais antiga que este lançador ({Version}).\n\nNas versões antigas o jogo abre antes de os shaders estarem prontos, e trava com texturas faltando.\n\nAtualizar a pasta do port agora? (suas configurações são mantidas)",
                        $"The port folder is version {InstalledVersion()}, older than this launcher ({Version}).\n\nOlder versions open the game before the shaders are ready, and it stutters with textures missing.\n\nUpdate the port folder now? (your settings are kept)"),
                        "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    _ = UpdatePort();
                    return;
                }
                // Too little virtual memory: the game closes on entering the world (Gpu.MemoryOk).
                if (!Gpu.MemoryOk(this, T)) return;
                // What F1 changed since the boxes were filled comes into them first: SaveOptions
                // writes the boxes, and would put the old choices back.
                if (AdoptMenuChoices()) LoadOptions();
                SaveOptions(false);
                LaunchMatport(game);
            }
            else Process.Start(new ProcessStartInfo { FileName = game.ExecutablePath, Arguments = game.Arguments, WorkingDirectory = Directory.Exists(game.WorkingDirectory) ? game.WorkingDirectory : Path.GetDirectoryName(game.ExecutablePath)!, UseShellExecute = true });
            game.LastPlayedUtc = DateTime.UtcNow; game.LaunchCount++;
            Save();
            // Out of the game's way: minimised and idle while it runs. The port's is minimised
            // once its window shows (WatchGame): until then the preparation's bar is here.
            if (!game.IsMatport)
            {
                WindowState = FormWindowState.Minimized;
                _stage.Paused = true;
            }
            RefreshHome();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, T("Não foi possível iniciar o jogo", "Could not start game"), MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void LaunchMatport(GameEntry game)
    {
        var root = FindRepositoryRoot();
        if (root == null) { Setup(false); root = FindRepositoryRoot(); }
        if (root == null) throw new DirectoryNotFoundException(T("Escolha a pasta do port em Ferramentas.", "Pick the port folder in Tools."));
        var script = Path.Combine(root, "scripts", "play-foxhound.ps1");
        if (!File.Exists(script)) throw new FileNotFoundException("scripts/play-foxhound.ps1", script);
        try { File.WriteAllText(Path.Combine(root, "game-path.txt"), game.ExecutablePath); } catch { }
        StopLeftovers(root);
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, WorkingDirectory = root };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(script);
        psi.ArgumentList.Add("-Exe"); psi.ArgumentList.Add(game.ExecutablePath);
        psi.ArgumentList.Add("-Build"); psi.ArgumentList.Add("release");
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        // DLSS and this layer's frame generation run on NVIDIA only (the script checks again).
        bool nvidia = Gpu.DlssPossible;
        psi.ArgumentList.Add("-Dlss");
        psi.ArgumentList.Add(game.DlssMode is "off" or "quality" or "balanced" or "performance" or "dlaa" ? game.DlssMode : "quality");
        psi.ArgumentList.Add("-FgType");
        psi.ArgumentList.Add(game.FrameGenerationType is "auto" or "dlss" or "fsr" ? game.FrameGenerationType : "auto");
        psi.ArgumentList.Add(game.FrameGeneration ? "-FrameGen" : "-NoFrameGen");
        psi.ArgumentList.Add("-FrameGenX");
        psi.ArgumentList.Add((game.FrameGenerationType == "fsr" ? 2 : Math.Clamp(game.FrameGenerationMultiplier, 2, 6)).ToString());
        if (game.ModMenu) psi.ArgumentList.Add("-Cheats");
        if (_settings.PreloadMode == "always") psi.ArgumentList.Add("-Preload");
        if (_settings.PreloadMode == "never") psi.ArgumentList.Add("-NoAutoPreload");
        // No console window: the script's output is read here, for the preparation's bar on the
        // home screen and for what to tell the player if it stops or fails (it was a window of
        // thousands of lines the player had to read; it asks nothing, so nothing waits on it).
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        psi.StandardOutputEncoding = oem;
        psi.StandardErrorEncoding = oem;
        StartScript(psi);
    }

    // ---- the play script, run without a window --------------------------------------------------

    /// <summary>The play script of the last PLAY, while it runs (the game runs inside it).</summary>
    private Process? _script;
    private readonly object _scriptLock = new();
    /// <summary>Its last lines, for the notice when it ends badly.</summary>
    private readonly Queue<string> _scriptTail = new();
    private StreamWriter? _scriptLog;
    private string? _scriptLogPath, _gameLogPath;
    /// <summary>The preparation before the game, as its output tells it: step, done, total.</summary>
    private (string Step, long Made, long Total)? _live;
    /// <summary>What went wrong, as the output said it: the preparation's exit code, a failure line.</summary>
    private int? _prepFailed;
    private string? _failure;
    private bool _sawGame, _minimizeOnGame, _cancelled;
    /// <summary>The script said where the game's log goes ("Log: …"): its files are ready and the
    /// game (or the preparation before it) starts. Before that it checks the runtime and NVIDIA's files.</summary>
    private bool _starting;
    private long _lastPush;
    /// <summary>When the last PLAY started: a crashes.log written after it is this run's.</summary>
    private DateTime _startedUtc;

    private static readonly Regex ShadersLine = new(@"^(\d+) shaders in the cache(, (\d+) do not translate)?", RegexOptions.Compiled);
    private static readonly Regex ToMakeLine = new(@"pipelines known, .*?(\d+) to make", RegexOptions.Compiled);
    private static readonly Regex MadeLine = new(@"^(\d+) made in ", RegexOptions.Compiled);
    private static readonly Regex LibraryStart = new(@"^into the pipeline library: (\d+) pipelines", RegexOptions.Compiled);
    private static readonly Regex LibraryLine = new(@"^(\d+) of (\d+) in the library", RegexOptions.Compiled);
    private static readonly Regex PreloadEnd = new(@"^Preload (done|ended with code (-?\d+)) after", RegexOptions.Compiled);

    private bool ScriptRunning => _script is { } s && !s.HasExited;

    private void StartScript(ProcessStartInfo psi)
    {
        // A new start: the console begins empty, and a failure shown before goes.
        _cmd.Clear();
        while (_consoleNew.TryDequeue(out _)) { }
        _consoleError = false;
        _startedUtc = DateTime.UtcNow;
        lock (_scriptLock)
        {
            _scriptTail.Clear();
            _live = null; _prepFailed = null; _failure = null; _gameLogPath = null;
            _sawGame = false; _cancelled = false; _starting = false;
            try
            {
                var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bravice", "logs");
                Directory.CreateDirectory(logs);
                _scriptLogPath = Path.Combine(logs, $"bravice-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                _scriptLog = new StreamWriter(_scriptLogPath, false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
            }
            catch (Exception) { _scriptLog = null; _scriptLogPath = null; }
        }
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) ScriptLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) ScriptLine(e.Data); };
        p.Exited += (_, _) => { try { BeginInvoke(ScriptEnded); } catch (Exception) { } };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _script = p;
        _minimizeOnGame = true;
    }

    /// <summary>A line of the script's output (on a reader thread): kept, and read for the bar.</summary>
    private void ScriptLine(string line)
    {
        bool push = false;
        // To the console as the console window showed it, without its colour codes.
        _consoleNew.Enqueue(Ansi.Replace(line, ""));
        lock (_scriptLock)
        {
            _scriptLog?.WriteLine(line);
            _scriptTail.Enqueue(line);
            while (_scriptTail.Count > 300) _scriptTail.Dequeue();
            var t = line.TrimStart();
            if (t.StartsWith("# preload: ")) t = t["# preload: ".Length..];
            Match m;
            if (t.StartsWith("Log: "))
            {
                _gameLogPath = t[5..].Trim();
                _starting = true;
                push = true;
            }
            else if ((m = ShadersLine.Match(t)).Success)
            {
                long n = long.Parse(m.Groups[1].Value);
                _live = ("shaders", n, m.Groups[3].Success ? n : 0);
                push = true;
            }
            else if ((m = ToMakeLine.Match(t)).Success)
            {
                _live = ("pipelines", 0, long.Parse(m.Groups[1].Value));
                push = true;
            }
            else if ((m = MadeLine.Match(t)).Success && _live is { Step: "pipelines" } made)
            {
                _live = ("pipelines", made.Total, made.Total);
                push = true;
            }
            else if ((m = LibraryStart.Match(t)).Success)
            {
                _live = ("library", 0, long.Parse(m.Groups[1].Value));
                push = true;
            }
            else if ((m = LibraryLine.Match(t)).Success)
            {
                _live = ("library", long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value));
                push = true;
            }
            else if ((m = PreloadEnd.Match(t)).Success)
            {
                if (m.Groups[2].Success) _prepFailed = int.Parse(m.Groups[2].Value);
                _live = null;
                push = true;
            }
            else if (_failure == null && (t.Contains("host GPU failure") || t.Contains("memory allocation of") || t.Contains("unhandled exception")
                     || t.Contains("panicked at") || t.Contains("device removed") || t.Contains("SHA-256 mismatch")
                     || t.Contains("0x887E0003") || t.Contains("has no mesh shaders") || t.Contains("no host D3D12 device")))
                _failure = Ansi.Replace(t, "");
        }
        // The bar at most four times a second (the preparation writes thousands of lines).
        long now = Environment.TickCount64;
        if (push && now - Interlocked.Read(ref _lastPush) > 250)
        {
            Interlocked.Exchange(ref _lastPush, now);
            try { BeginInvoke(WatchGame); } catch (Exception) { }
        }
    }

    /// <summary>The script ended (the game closed, or it never opened): what to tell the player.</summary>
    private void ScriptEnded()
    {
        // (Its last lines come after the exit is told: the parameterless wait reads them to the end.)
        try { _script?.WaitForExit(); } catch (Exception) { }
        string[] tail;
        int code;
        lock (_scriptLock)
        {
            tail = _scriptTail.ToArray();
            try { code = _script?.ExitCode ?? 0; } catch (Exception) { code = 0; }
            _scriptLog?.Dispose(); _scriptLog = null;
            _live = null;
        }
        _script = null;
        _minimizeOnGame = false;
        WatchGame();
        RefreshHome();
        if (_cancelled)
        {
            Notice(T("Preparação interrompida. O que já foi preparado fica guardado: o próximo JOGAR continua de onde parou.",
                     "Preparation stopped. What was prepared is kept: the next PLAY goes on from there."), MessageBoxIcon.Information, false);
            return;
        }
        string? why = _failure;
        // A crash the runtime noted (crashes.log, written after this PLAY began): its last line says what.
        string? crashed = CrashSince(_startedUtc);
        why ??= crashed;
        // Anything that went wrong stays in the console, in red, until the next PLAY (or ✕).
        void Failed() { _consoleError = true; UpdateConsole(); }
        if (!_sawGame)
        {
            Failed();
            // The script's own last words: its notices, not the game's INFO lines.
            var said = tail.Select(l => Ansi.Replace(l, "")).Where(l => l.Trim().Length > 0 && !l.Contains(" INFO ") && !l.TrimStart().StartsWith("# preload:")).TakeLast(6).ToArray();
            string all = string.Join("\n", said);
            string advice = Advice(why ?? all, beforeGame: true);
            Notice(T("O jogo não abriu.", "The game did not open.") + "\n\n" + (said.Length > 0 ? all + "\n\n" : "") + T("Como resolver: ", "What to do: ") + advice, MessageBoxIcon.Error, true);
            return;
        }
        if (why != null)
        {
            Failed();
            Notice(T("O jogo fechou com um erro:", "The game closed with an error:") + "\n\n" + why + "\n\n" + T("Como resolver: ", "What to do: ") + Advice(why, beforeGame: false), MessageBoxIcon.Error, true);
            return;
        }
        // (A game the player closed ends the title first, which the script says; a crash without a
        // line ends without it.)
        if (code != 0 && !tail.Any(l => l.Contains("(the title ended)")))
        {
            Failed();
            Notice(T($"O jogo fechou de forma inesperada (código {code}).", $"The game closed unexpectedly (code {code}).") + "\n\n" + T("Como resolver: ", "What to do: ") + Advice("", beforeGame: false), MessageBoxIcon.Error, true);
            return;
        }
        if (_prepFailed is { } failed)
        {
            Failed();
            Notice(T($"A preparação dos shaders parou antes do fim (código {failed}). O jogo abriu assim mesmo; o que faltou é preparado na próxima vez. Se repetir, mande os logs.",
                     $"The shader preparation stopped before the end (code {failed}). The game opened all the same; what is missing is prepared next time. If it happens again, send the logs."), MessageBoxIcon.Warning, true);
        }
    }

    /// <summary>The last line the runtime wrote in crashes.log if it wrote there after <paramref name="since"/>.</summary>
    private static string? CrashSince(DateTime since)
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bravice", "data", "7952987A", "crashes.log");
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) <= since) return null;
            var last = File.ReadLines(file).Where(l => l.Trim().Length > 0).TakeLast(3).ToArray();
            return last.Length > 0 ? string.Join("\n", last) : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>What to do about a failure, by what it said.</summary>
    private string Advice(string what, bool beforeGame)
    {
        if (what.Contains("mesh shader", StringComparison.OrdinalIgnoreCase))
            return T("Esta placa de vídeo não tem mesh shaders, que o jogo usa para desenhar o mundo. É preciso NVIDIA RTX 20 ou mais nova, AMD Radeon RX 6000 ou mais nova, ou Intel Arc.",
                     "This graphics card has no mesh shaders, which the game draws the world with. It needs an NVIDIA RTX 20 or newer, an AMD Radeon RX 6000 or newer, or an Intel Arc.");
        if (what.Contains("shader model", StringComparison.OrdinalIgnoreCase) || what.Contains("Agility", StringComparison.OrdinalIgnoreCase) || what.Contains("0x887E0003"))
            return T("O Direct3D 12 deste PC não roda os shaders do jogo (shader model 6.6). Atualize o Windows e o driver da placa de vídeo e clique em JOGAR de novo: no Windows 10, o runtime novo da Microsoft é baixado sozinho.",
                     "This PC's Direct3D 12 does not run the game's shaders (shader model 6.6). Update Windows and the graphics driver and click PLAY again: on Windows 10, Microsoft's newer runtime is downloaded by itself.");
        if (what.Contains("SHA-256", StringComparison.OrdinalIgnoreCase))
            return T("O download do runtime veio corrompido. Confira a internet e clique em JOGAR de novo; se o antivírus bloquear o bravice.exe, libere a pasta do port nele.",
                     "The runtime's download came corrupted. Check the internet and click PLAY again; if the antivirus blocks bravice.exe, allow the port folder in it.");
        if (what.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) || what.Contains("Acesso negado", StringComparison.OrdinalIgnoreCase) || what.Contains("being used by another process", StringComparison.OrdinalIgnoreCase) || what.Contains("sendo usado por outro processo", StringComparison.OrdinalIgnoreCase))
            return T("Um arquivo do port está bloqueado. Feche o jogo se ele ainda estiver aberto (Gerenciador de Tarefas → bravice.exe), libere a pasta do port no antivírus e clique em JOGAR de novo.",
                     "A file of the port is locked. Close the game if it is still open (Task Manager → bravice.exe), allow the port folder in the antivirus and click PLAY again.");
        if (what.Contains("out of VRAM", StringComparison.OrdinalIgnoreCase) || what.Contains("E_OUTOFMEMORY") || what.Contains("0x8007000E"))
            return T("A memória da placa de vídeo acabou. Na aba Gráficos, ponha Texturas em Média (ou Baixa), use o perfil Series S e feche outros programas que usam a placa.",
                     "The graphics card ran out of memory. In the Graphics tab, set Textures to Medium (or Low), use the Series S profile and close other programs that use the card.");
        if (what.Contains("FidelityFX", StringComparison.OrdinalIgnoreCase) || what.Contains("AMD FSR", StringComparison.OrdinalIgnoreCase))
            return T("Os arquivos do AMD FSR não puderam ser preparados. Confira a internet e clique em JOGAR de novo; sem eles o jogo usa o upscaler dele mesmo.",
                     "AMD FSR's files could not be prepared. Check the internet and click PLAY again; without them the game uses its own upscaler.");
        if (what.Contains("memory allocation of"))
            return T("Falta memória virtual (RAM + arquivo de paginação). Aumente o arquivo de paginação para 64 GB menos a sua RAM: tecla Windows → \"Exibir configurações avançadas do sistema\" → Desempenho → Configurações → Avançado → Memória virtual → Alterar. Depois reinicie o PC.",
                     "Not enough virtual memory (RAM + page file). Grow the page file to 64 GB minus your RAM: Windows key → \"View advanced system settings\" → Performance → Settings → Advanced → Virtual memory → Change. Then restart the PC.");
        if (what.Contains("host GPU failure") || what.Contains("device removed"))
            return T("Falha da placa de vídeo. Atualize o driver, feche outros programas que usam a placa e tente de novo. Se repetir, abra uma issue no GitHub com os logs.",
                     "A graphics card failure. Update the driver, close other programs that use the card and try again. If it happens again, open an issue on GitHub with the logs.");
        if (beforeGame && (what.Contains("internet", StringComparison.OrdinalIgnoreCase) || what.Contains("download", StringComparison.OrdinalIgnoreCase)))
            return T("Confira a internet: na primeira vez o runtime e os arquivos da NVIDIA são baixados. Depois clique em JOGAR de novo.",
                     "Check the internet connection: the first time, the runtime and NVIDIA's files are downloaded. Then click PLAY again.");
        if (beforeGame && (what.Contains("No ") || what.Contains("not found", StringComparison.OrdinalIgnoreCase)))
            return T("Confira em Ferramentas a pasta do port e o executável do jogo (game_scarlett_master.exe).",
                     "Check the port folder and the game's executable (game_scarlett_master.exe) in Tools.");
        return T("Tente JOGAR de novo. Se repetir, abra uma issue no GitHub com os logs (o mais novo em %LOCALAPPDATA%\\bravice\\logs e o crashes.log).",
                 "Try PLAY again. If it happens again, open an issue on GitHub with the logs (the newest in %LOCALAPPDATA%\\bravice\\logs and crashes.log).");
    }

    /// <summary>Brings the launcher back and tells the player; with <paramref name="logs"/>, offers the logs' folder.</summary>
    private void Notice(string text, MessageBoxIcon icon, bool logs)
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (!logs)
        {
            MessageBox.Show(this, text, "BRA VIce", MessageBoxButtons.OK, icon);
            return;
        }
        var folder = Path.GetDirectoryName(_scriptLogPath ?? _gameLogPath ?? "") ?? "";
        if (MessageBox.Show(this, text + "\n\n" + T("Abrir a pasta dos logs?", "Open the logs' folder?"), "BRA VIce", MessageBoxButtons.YesNo, icon) == DialogResult.Yes
            && Directory.Exists(folder))
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true }); } catch (Exception) { }
    }

    /// <summary>PLAY while the preparation runs before the game: asks, then stops it (and its processes).</summary>
    private void CancelPreparation()
    {
        if (PlayStage != "preparing") return;
        if (MessageBox.Show(this, T("Parar a preparação? O jogo não abre agora. O que já foi feito fica guardado, e o próximo JOGAR continua de onde parou.",
                "Stop the preparation? The game does not open now. What was done is kept, and the next PLAY goes on from there."), "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _cancelled = true;
        try { _script?.Kill(entireProcessTree: true); } catch (Exception) { }
    }

    /// <summary>
    /// A preparation left running by an earlier launcher (closed, crashed) goes on without a window
    /// and fights the new one for the CPU, the card and the same cache: 6 pipelines then took
    /// minutes and one "hung for 180 s". Before PLAY, every windowless bravice.exe of this port is
    /// stopped with the script that started it (else that script opens the game when it ends).
    /// A bravice.exe with a window is a game being played: then nothing is touched.
    /// </summary>
    private void StopLeftovers(string root)
    {
        if (ScriptRunning) return;
        var mine = new List<Process>();
        foreach (var p in RuntimeProcesses())
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch (Exception) { }
            if (path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.MainWindowHandle != IntPtr.Zero) return;
            mine.Add(p);
        }
        foreach (var p in mine)
        {
            try
            {
                var parent = ParentOf(p);
                if (parent is { ProcessName: var name } && name.Equals("powershell", StringComparison.OrdinalIgnoreCase))
                    parent.Kill(entireProcessTree: true);
                else if (!p.HasExited)
                    p.Kill(entireProcessTree: true);
            }
            catch (Exception) { }
        }
        foreach (var p in mine) try { p.WaitForExit(3000); } catch (Exception) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation { public IntPtr Reserved1, PebBaseAddress, Reserved2a, Reserved2b, UniqueProcessId, InheritedFromUniqueProcessId; }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, ref BasicInformation info, int size, out int returned);

    private static Process? ParentOf(Process p)
    {
        try
        {
            var info = new BasicInformation();
            if (NtQueryInformationProcess(p.Handle, 0, ref info, Marshal.SizeOf(info), out _) != 0) return null;
            var parent = Process.GetProcessById(info.InheritedFromUniqueProcessId.ToInt32());
            // A reused id is a younger process than its "child".
            return parent.StartTime <= p.StartTime ? parent : null;
        }
        catch (Exception) { return null; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // The game (and its start) is left alone; a preparation is not: without this window it goes on
        // unseen, and the next PLAY would run a second one beside it.
        if (PlayStage == "preparing")
            try { _script?.Kill(entireProcessTree: true); } catch (Exception) { }
        base.OnFormClosing(e);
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

    private bool ChooseMatportRepository(bool quiet)
    {
        using var dialog = new FolderBrowserDialog { Description = T("Selecione a pasta do port (zip depois de extrair)", "Select the port's folder (the zip, once extracted)"), UseDescriptionForTitle = true };
        if (Directory.Exists(_settings.MatportRepositoryPath)) dialog.SelectedPath = _settings.MatportRepositoryPath;
        while (true)
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            if (File.Exists(Path.Combine(dialog.SelectedPath, "scripts", "play-foxhound.ps1"))) break;
            MessageBox.Show(this, T("Esta não é a pasta do port. Selecione a pasta do port (zip depois de extrair).", "This is not the port's folder. Select the port's folder (the zip, once extracted)."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        // Selecting a folder only updates settings. It must never close/restart the
        // launcher; keep the current window and refresh its views in place.
        _settings.MatportRepositoryPath = dialog.SelectedPath;
        try { Save(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, T($"Não foi possível salvar a pasta: {ex.Message}", $"Could not save the folder: {ex.Message}"),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        _stage.PortFolder = dialog.SelectedPath;
        _stage.Reload();
        try { LoadOptions(); }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                T($"A pasta foi salva, mas não foi possível atualizar as opções: {ex.Message}",
                  $"The folder was saved, but the options could not be refreshed: {ex.Message}"),
                "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        RefreshHome();
        if (!quiet) MessageBox.Show(this, T("Pasta do port salva.", "Port folder saved."), "BRA VIce");
        return true;
    }

    private void RunDependencyScript(string file)
    {
        var root = FindRepositoryRoot();
        if (root == null) { Setup(false); return; }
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
#endif

/// <summary>A section of the settings window: a rounded panel with a pink heading.</summary>
internal sealed class SectionPanel : Panel
{
    public string Heading { get; set; } = "";

    public SectionPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Back;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, 14);
        using var fill = new SolidBrush(Theme.Card); g.FillPath(fill, path);
        using var head = Theme.Ui(8.5f, FontStyle.Bold);
        using var brush = new SolidBrush(Theme.Muted);
        g.DrawString(Heading.ToUpperInvariant(), head, brush, 18, 12);
    }
}

/// <summary>The settings of one game: a dark window in sections, with switches and button pairs.</summary>
internal sealed class GameEditForm : Form
{
    private readonly GameEntry _game;
    private readonly bool _english;
    private readonly bool _matport;
    private readonly TextBox _name = new(), _exe = new(), _args = new(), _working = new(), _cover = new();
    private readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Ink };
    private readonly PillButton _seriesX = new() { Text = "Series X", Size = new Size(170, 40), Radius = 10 };
    private readonly PillButton _seriesS = new() { Text = "Series S", Size = new Size(170, 40), Radius = 10 };
    private readonly ComboBox _dlss = new();
    private readonly Toggle _frameGen = new() { Width = 420 };
    private readonly ComboBox _fgType = new();
    private readonly PillButton[] _times = [new() { Text = "2x" }, new() { Text = "3x" }, new() { Text = "4x" }];
    private readonly Toggle _modMenu = new() { Width = 520 };
    private string _console;
    private int _multiplier;

    private string T(string pt, string en) => _english ? en : pt;

    public GameEditForm(GameEntry game, bool english)
    {
        _game = game;
        _english = english;
        _matport = game.IsMatport || Path.GetFileNameWithoutExtension(game.ExecutablePath).Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
        _console = game.ConsoleProfile == "series-s" ? "series-s" : "series-x";
        _multiplier = Math.Clamp(game.FrameGenerationMultiplier, 2, 4);
        Text = T("Ajustes do jogo", "Game settings");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Ui(10f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        ClientSize = new Size(780, _matport ? 760 : 470);

        // Header
        var title = new Label { Text = T("Ajustes do jogo", "Game settings"), Font = Theme.Display(20f), ForeColor = Theme.Pink, BackColor = Theme.Back, AutoSize = false };
        title.SetBounds(28, 18, 500, 40);
        var sub = new Label { Text = game.Name, Font = Theme.Ui(10f), ForeColor = Theme.Muted, BackColor = Theme.Back };
        sub.SetBounds(30, 58, 600, 22);
        Controls.Add(title); Controls.Add(sub);

        // Game
        var gameSec = new SectionPanel { Heading = T("JOGO", "GAME") };
        gameSec.SetBounds(24, 92, 732, _matport ? 214 : 262);
        int y = 40;
        Field(gameSec, T("Nome", "Name"), _name, game.Name, ref y, null);
        Field(gameSec, T("Executável", "Executable"), _exe, game.ExecutablePath, ref y, () => Browse(_exe, "game_scarlett_master.exe|game_scarlett_master.exe|*.exe|*.exe"));
        if (!_matport)
        {
            Field(gameSec, T("Argumentos", "Arguments"), _args, game.Arguments, ref y, null);
            Field(gameSec, T("Pasta de trabalho", "Working folder"), _working, game.WorkingDirectory, ref y, () => BrowseFolder(_working));
        }
        Field(gameSec, T("Imagem de capa", "Cover image"), _cover, game.CoverPath, ref y, () => { Browse(_cover, "Images|*.png;*.jpg;*.jpeg;*.bmp"); ShowPreview(); });
        _cover.TextChanged += (_, _) => ShowPreview();
        _preview.SetBounds(640, 40, 72, 100);
        gameSec.Controls.Add(_preview);
        ShowPreview();
        Controls.Add(gameSec);

        int bottom = gameSec.Bottom;
        if (_matport)
        {
            // Picture
            var pic = new SectionPanel { Heading = T("IMAGEM", "PICTURE") };
            pic.SetBounds(24, bottom + 14, 732, 266);
            Label(pic, T("Console", "Console"), 44);
            _seriesX.SetBounds(220, 36, 170, 40); _seriesS.SetBounds(396, 36, 170, 40);
            _seriesX.Click += (_, _) => { _console = "series-x"; Paint2(); };
            _seriesS.Click += (_, _) => { _console = "series-s"; Paint2(); };
            pic.Controls.Add(_seriesX); pic.Controls.Add(_seriesS);

            Label(pic, "DLSS", 94);
            Combo(_dlss, [T("DLAA  (melhor imagem)", "DLAA  (best picture)"), T("Qualidade", "Quality"), T("Equilibrado", "Balanced"), T("Desempenho  (recomendado)", "Performance  (recommended)"), T("Desligado  (upscaler do jogo)", "Off  (game's upscaler)")]);
            _dlss.SelectedIndex = game.DlssMode switch { "dlaa" => 0, "quality" => 1, "balanced" => 2, "off" => 4, _ => 3 };
            _dlss.SetBounds(222, 90, 480, 30);
            pic.Controls.Add(_dlss);

            _frameGen.Text = T("Geração de quadros", "Frame generation");
            _frameGen.On = game.FrameGeneration;
            _frameGen.SetBounds(20, 134, 300, 30);
            _frameGen.Changed += (_, _) => Paint2();
            pic.Controls.Add(_frameGen);
            for (int i = 0; i < _times.Length; i++)
            {
                int n = i + 2;
                _times[i].SetBounds(330 + i * 76, 130, 70, 38);
                _times[i].Radius = 10;
                _times[i].Click += (_, _) => { _multiplier = n; Paint2(); };
                pic.Controls.Add(_times[i]);
            }
            Label(pic, T("Tipo de geração", "Generation type"), 186);
            Combo(_fgType, [T("Automático", "Automatic"), "NVIDIA DLSS", T("AMD FSR 3  (só 2x)", "AMD FSR 3  (2x only)")]);
            _fgType.SelectedIndex = game.FrameGenerationType switch { "dlss" => 1, "fsr" => 2, _ => 0 };
            _fgType.SelectedIndexChanged += (_, _) => Paint2();
            _fgType.SetBounds(222, 182, 480, 30);
            pic.Controls.Add(_fgType);
            var note = new Label { ForeColor = Theme.Muted, BackColor = Theme.Card, Font = Theme.Ui(8.5f), AutoSize = false };
            note.SetBounds(20, 224, 690, 34);
            note.Text = Gpu.DlssPossible
                ? T("3x e 4x pedem uma RTX 50. O FSR 3 precisa do DLSS ligado e só faz 2x. Mais opções na aba Desempenho.", "3x and 4x need an RTX 50. FSR 3 needs DLSS on and only does 2x. More options in the Performance tab.")
                : T($"{Gpu.Main}: upscale AMD FSR 4/3.1 e geração de quadros FSR 3 (só 2x).", $"{Gpu.Main}: AMD FSR 4/3.1 upscaling and FSR 3 frame generation (2x only).");
            pic.Controls.Add(note);
            if (!Gpu.DlssPossible) { _fgType.Enabled = false; for (int i = 1; i < _times.Length; i++) _times[i].Enabled = false; }
            Controls.Add(pic);

            // Extras
            var extra = new SectionPanel { Heading = "EXTRAS" };
            extra.SetBounds(24, pic.Bottom + 14, 732, 96);
            _modMenu.Text = T("Mod menu F11 (cheats)  ·  faça backup dos saves antes", "F11 mod menu (cheats)  ·  back up your saves first");
            _modMenu.On = game.ModMenu;
            _modMenu.SetBounds(20, 44, 680, 32);
            extra.Controls.Add(_modMenu);
            Controls.Add(extra);
            bottom = extra.Bottom;
            Paint2();
        }

        // Save bar
        var cancel = new PillButton { Text = T("CANCELAR", "CANCEL"), Size = new Size(150, 46), Radius = 12 };
        var save = new PillButton { Text = T("SALVAR", "SAVE"), Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(170, 46), Radius = 12 };
        save.Font = Theme.Ui(11f, FontStyle.Bold | FontStyle.Italic);
        save.Location = new Point(ClientSize.Width - save.Width - 24, ClientSize.Height - 66);
        cancel.Location = new Point(save.Left - cancel.Width - 12, save.Top);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        save.Click += (_, _) => { Store(); DialogResult = DialogResult.OK; Close(); };
        Controls.Add(cancel); Controls.Add(save);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
        return base.ProcessDialogKey(keyData);
    }

    /// <summary>The button pairs and the multiplier as chosen now.</summary>
    private void Paint2()
    {
        _seriesX.Active = _console == "series-x"; _seriesS.Active = _console == "series-s";
        _seriesX.Ink = _seriesX.Active ? Theme.Text : Theme.Muted; _seriesS.Ink = _seriesS.Active ? Theme.Text : Theme.Muted;
        bool fsr = _fgType.SelectedIndex == 2;
        if (fsr) _multiplier = 2;
        for (int i = 0; i < _times.Length; i++)
        {
            _times[i].Active = _multiplier == i + 2;
            _times[i].Ink = _times[i].Active ? Theme.Text : Theme.Muted;
            _times[i].Enabled = _frameGen.On && ((Gpu.DlssPossible && !fsr) || i == 0);
            _times[i].Invalidate();
        }
        _seriesX.Invalidate(); _seriesS.Invalidate();
    }

    private void Store()
    {
        _game.Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : _game.Name;
        _game.ExecutablePath = _exe.Text.Trim();
        _game.CoverPath = _cover.Text.Trim();
        _game.IsMatport = Path.GetFileNameWithoutExtension(_game.ExecutablePath).Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
        if (!_matport)
        {
            _game.Arguments = _args.Text;
            _game.WorkingDirectory = _working.Text.Trim();
            return;
        }
        _game.WorkingDirectory = Path.GetDirectoryName(_game.ExecutablePath) ?? _game.WorkingDirectory;
        _game.ConsoleProfile = _console;
        _game.DlssMode = _dlss.SelectedIndex switch { 0 => "dlaa", 1 => "quality", 2 => "balanced", 4 => "off", _ => "performance" };
        _game.FrameGeneration = _frameGen.On;
        _game.FrameGenerationType = _fgType.SelectedIndex switch { 1 => "dlss", 2 => "fsr", _ => "auto" };
        _game.FrameGenerationMultiplier = _multiplier;
        _game.ModMenu = _modMenu.On;
    }

    private void ShowPreview()
    {
        var old = _preview.Image;
        _preview.Image = GameCard.LoadCover(_cover.Text.Trim());
        old?.Dispose();
    }

    private static void Label(Control into, string text, int y)
    {
        into.Controls.Add(new Label { Text = text.ToUpperInvariant(), Left = 20, Top = y, Width = 190, Height = 22, ForeColor = Theme.Muted, BackColor = Theme.Card, Font = Theme.Ui(8.5f, FontStyle.Bold) });
    }

    private static void Combo(ComboBox combo, string[] items)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.FlatStyle = FlatStyle.Flat;
        combo.Items.AddRange(items);
        combo.BackColor = Theme.Ink;
        combo.ForeColor = Theme.Text;
        combo.Font = Theme.Ui(10f);
    }

    private void Field(Control into, string label, TextBox box, string value, ref int y, Action? browse)
    {
        Label(into, label, y + 6);
        box.Text = value;
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Ink;
        box.ForeColor = Theme.Text;
        box.Font = Theme.Ui(10f);
        int width = browse == null ? 400 : 300;
        box.SetBounds(222, y + 2, width, 28);
        into.Controls.Add(box);
        if (browse != null)
        {
            var b = new PillButton { Icon = "📂", Text = T("Procurar", "Browse"), Radius = 8, Font = Theme.Ui(9f, FontStyle.Bold) };
            b.SetBounds(528, y, 100, 34);
            b.Click += (_, _) => browse();
            into.Controls.Add(b);
        }
        y += 44;
    }

    private void Browse(TextBox box, string filter)
    {
        using var d = new OpenFileDialog { Filter = filter };
        try { if (File.Exists(box.Text)) d.InitialDirectory = Path.GetDirectoryName(box.Text); } catch { }
        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName;
    }

    private void BrowseFolder(TextBox box)
    {
        using var d = new FolderBrowserDialog();
        if (Directory.Exists(box.Text)) d.SelectedPath = box.Text;
        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _preview.Image?.Dispose();
        base.Dispose(disposing);
    }
}
