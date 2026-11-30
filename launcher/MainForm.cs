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

/// <summary>Colours, fonts and drawing helpers (BRA VIce 3.1, a Leonida sunset theme).</summary>
internal static class Theme
{
    public static readonly Color Back = Color.FromArgb(12, 7, 22);
    public static readonly Color Ink = Color.FromArgb(17, 10, 30);
    public static readonly Color Side = Color.FromArgb(20, 12, 34);
    public static readonly Color Card = Color.FromArgb(30, 18, 50);
    public static readonly Color CardHover = Color.FromArgb(52, 30, 82);
    public static readonly Color Glass = Color.FromArgb(150, 16, 9, 30);
    public static readonly Color Line = Color.FromArgb(60, 255, 255, 255);
    public static readonly Color Text = Color.FromArgb(252, 246, 255);
    public static readonly Color Muted = Color.FromArgb(206, 190, 226);
    public static readonly Color Pink = Color.FromArgb(255, 64, 150);
    public static readonly Color Orange = Color.FromArgb(255, 152, 60);
    public static readonly Color Purple = Color.FromArgb(124, 58, 237);
    public static readonly Color Cyan = Color.FromArgb(60, 220, 240);
    public static readonly Color Green = Color.FromArgb(90, 232, 160);
    public static readonly Color Red = Color.FromArgb(255, 104, 124);

    public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);
    public static Font Display(float size) => new("Segoe UI Black", size, FontStyle.Italic);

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
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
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
    }

    private readonly List<Slide> _slides = [];
    private int _index, _next = -1;
    private float _t = 1f;
    private Bitmap? _sharp, _blur;
    private readonly System.Windows.Forms.Timer _every = new() { Interval = 9000 };
    private readonly System.Windows.Forms.Timer _frame = new() { Interval = 15 };
    private readonly Stopwatch _clock = new();
    private bool _paused;
    public const int RailWidth = 86, TopHeight = 84;
    public event EventHandler? SlideChanged;

    public Stage()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Back;
        _every.Tick += (_, _) => Next(1);
        _frame.Tick += (_, _) => Tick();
        Reload();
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

    private const string AssetsApi = "https://api.github.com/repos/0moonknight/BR_Matport-VI_Nvidia_AMD/releases/tags/launcher-assets";

    private static List<string> Images(string? port) =>
        Folders(port).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d))
            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(16).ToList();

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

    /// <summary>Reads the folders again (the built-in sunset first), in the background.</summary>
    public void Reload()
    {
        var port = PortFolder;
        Task.Run(() =>
        {
            var files = Images(port);
            // Nothing of the user's: the project's own backgrounds, fetched once from its release.
            if (files.Count == 0 && FetchDefaults()) files = Images(port);
            var loaded = new List<Slide>();
            foreach (var f in files)
            {
                var b = LoadScaled(f);
                if (b != null) loaded.Add(new Slide { Path = f, Source = b });
            }
            loaded.Add(new Slide { Source = Sunset(1920, 1080) });
            return loaded;
        }).ContinueWith(t =>
        {
            // A missing/unreadable backgrounds folder must not escape onto the UI
            // thread as an unhandled exception and close the launcher.
            if (!t.IsCompletedSuccessfully || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    foreach (var s in _slides) { s.Source?.Dispose(); s.Fitted?.Dispose(); s.Blurred?.Dispose(); }
                    _slides.Clear();
                    _slides.AddRange(t.Result);
                    _index = 0; _next = -1; _t = 1f;
                    Fit(_slides[0]);
                    Compose(true);
                    Invalidate(true);
                    SlideChanged?.Invoke(this, EventArgs.Empty);
                    if (!_paused && _slides.Count > 1) _every.Start();
                });
            }
            catch (InvalidOperationException) { /* The window was closing while the reload finished. */ }
        }, TaskScheduler.Default);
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
            Cover(g, s.Source, new RectangleF(0, 0, w, h));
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
        // Readability: darker on the left, where the cards are, and at the top and bottom.
        using (var left = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(200, Theme.Back), Color.FromArgb(10, Theme.Back), 0f))
            gs.FillRectangle(left, 0, 0, w, h);
        using (var low = new LinearGradientBrush(new Rectangle(0, h / 2, w, h / 2 + 1), Color.FromArgb(0, Theme.Back), Color.FromArgb(190, Theme.Back), 90f))
            gs.FillRectangle(low, 0, h / 2, w, h / 2 + 1);
        using (var veil = new SolidBrush(Color.FromArgb(90, Theme.Back))) gb.FillRectangle(veil, 0, 0, w, h);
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

    /// <summary>Stops every timer (game running, window minimised) or starts them again.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) { _every.Stop(); if (_next >= 0) { _t = 1f; Tick(); } }
            else if (_slides.Count > 1) _every.Start();
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_slides.Count == 0 || ClientSize.Width < 10) return;
        Fit(_slides[_index]);
        if (_next >= 0) Fit(_slides[_next]);
        Compose(true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (_sharp == null) { e.Graphics.Clear(Theme.Back); return; }
        e.Graphics.DrawImage(_sharp, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // The icon rail and the top bar: glass over the blurred frame.
        Glass(g, new Rectangle(0, 0, RailWidth, Height), Color.FromArgb(170, Theme.Ink));
        using var line = new Pen(Theme.Line);
        g.DrawLine(line, RailWidth - 1, 0, RailWidth - 1, Height);
        g.DrawLine(line, RailWidth, TopHeight - 1, Width, TopHeight - 1);
        // Slide dots, bottom right.
        if (_slides.Count > 1)
        {
            Theme.Smooth(g);
            int dot = 8, gap = 8, total = _slides.Count * (dot + gap) + 14;
            float x = Width - 40 - total - 90, y = Height - 44;
            for (int i = 0; i < _slides.Count; i++)
            {
                bool on = i == Index;
                using var b = new SolidBrush(on ? Theme.Pink : Color.FromArgb(120, 255, 255, 255));
                float wdt = on ? dot + 14 : dot;
                using var p = Theme.Round(new RectangleF(x, y, wdt, dot), dot / 2f);
                g.FillPath(b, p);
                x += wdt + gap;
            }
        }
    }

    /// <summary>The blurred frame in <paramref name="area"/> of this stage, drawn at <paramref name="at"/> in <paramref name="g"/>, then <paramref name="tint"/> over it.</summary>
    public void Glass(Graphics g, Rectangle area, Color tint, Point? at = null)
    {
        var dest = new Rectangle(at ?? area.Location, area.Size);
        if (_blur != null) g.DrawImage(_blur, dest, area, GraphicsUnit.Pixel);
        using var b = new SolidBrush(tint);
        g.FillRectangle(b, dest);
    }

    public void Sharp(Graphics g, Rectangle area, Point at)
    {
        if (_sharp != null) g.DrawImage(_sharp, new Rectangle(at, area.Size), area, GraphicsUnit.Pixel);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _every.Dispose(); _frame.Dispose();
            foreach (var s in _slides) { s.Source?.Dispose(); s.Fitted?.Dispose(); s.Blurred?.Dispose(); }
            _sharp?.Dispose(); _blur?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>A card of frosted glass: the blurred backdrop behind it, tinted, with a thin edge.</summary>
internal class GlassCard : Panel
{
    public float Radius { get; set; } = 20;
    public Color Tint { get; set; } = Theme.Glass;
    public bool Accent { get; set; }

    public GlassCard()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Theme.Back;
    }

    private Stage? Stage
    {
        get
        {
            for (Control? c = Parent; c != null; c = c.Parent) if (c is Stage s) return s;
            return null;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var stage = Stage;
        var origin = stage == null ? Point.Empty : stage.PointToClient(PointToScreen(Point.Empty));
        var area = new Rectangle(origin, Size);
        if (stage != null) stage.Sharp(g, area, Point.Empty); else g.Clear(Theme.Back);
        Theme.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, Radius);
        g.SetClip(path);
        if (stage != null) stage.Glass(g, area, Tint, Point.Empty);
        else { using var b = new SolidBrush(Theme.Card); g.FillRectangle(b, ClientRectangle); }
        if (Accent)
        {
            using var top = new LinearGradientBrush(new RectangleF(0, 0, Width, 3), Theme.Pink, Theme.Orange, 0f);
            g.FillRectangle(top, 0, 0, Width, 3);
        }
        g.ResetClip();
        using var edge = new Pen(Theme.Line, 1f);
        g.DrawPath(edge, path);
    }
}

/// <summary>A label drawn over glass (no background of its own).</summary>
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

/// <summary>Big italic title in the sunset gradient.</summary>
internal sealed class SunsetTitle : Control
{
    public SunsetTitle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = Theme.Display(44f);
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        using var path = new GraphicsPath();
        path.AddString(Text, Font.FontFamily, (int)Font.Style, g.DpiY * Font.SizeInPoints / 72f, new PointF(2, 0), StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        using (var shadow = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
        {
            using var m = new Matrix();
            m.Translate(3, 4);
            using var sp = (GraphicsPath)path.Clone();
            sp.Transform(m);
            g.FillPath(shadow, sp);
        }
        using var brush = new LinearGradientBrush(new RectangleF(bounds.X, bounds.Y, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height)), Theme.Pink, Theme.Orange, 0f);
        g.FillPath(brush, path);
    }
}

/// <summary>A rounded button whose hover and press glide (see <see cref="Anim"/>).</summary>
internal sealed class PillButton : Control, IAnimated
{
    private bool _hover, _down;
    private float _h, _p;
    public Color Fill { get; set; } = Color.FromArgb(120, 30, 18, 50);
    public Color? FillTo { get; set; }
    public Color Ink { get; set; } = Theme.Text;
    public float Radius { get; set; } = 12;
    public string Icon { get; set; } = "";
    public bool Active { get; set; }
    public bool Static { get; set; }

    public PillButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = Theme.Ui(10f, FontStyle.Bold);
        Size = new Size(150, 44);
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
        _h = Anim.Toward(_h, th, 6f, dt);
        _p = Anim.Toward(_p, tp, 12f, dt);
        Invalidate();
        return _h != th || _p != tp;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Smooth(g);
        float inset = 2f + _p * 1.5f;
        var r = new RectangleF(inset, inset, Width - 2 * inset - 1, Height - 2 * inset - 1);
        using var path = Theme.Round(r, Radius);
        bool primary = FillTo != null;
        float lit = Active ? 1f : _h;
        if (primary && Enabled && _h > 0)
        {
            // A soft glow under the primary button.
            for (int i = 1; i <= 2; i++)
            {
                using var gp = Theme.Round(RectangleF.Inflate(r, i * 1.2f, i * 1.2f), Radius + i);
                using var glow = new Pen(Color.FromArgb((int)(70 * _h / i), Theme.Pink), 2f);
                g.DrawPath(glow, gp);
            }
        }
        Color a = Enabled ? Fill : Color.FromArgb(80, 40, 30, 60);
        Color b = Enabled ? FillTo ?? Fill : a;
        if (Enabled)
        {
            a = primary ? Theme.Lerp(a, Color.White, 0.14f * _h) : Theme.Lerp(a, Color.FromArgb(200, Theme.CardHover), lit);
            b = primary ? Theme.Lerp(b, Color.White, 0.14f * _h) : a;
        }
        using (var brush = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), a, b, LinearGradientMode.Horizontal)) g.FillPath(brush, path);
        if (!primary)
        {
            using var pen = new Pen(Theme.Lerp(Theme.Line, Theme.Pink, Active ? 0.85f : _h * 0.8f), 1.2f);
            g.DrawPath(pen, path);
        }
        var ink = Enabled ? Ink : Theme.Muted;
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
        var track = new RectangleF(1, (Height - 22) / 2f, 42, 22);
        using (var path = Theme.Round(track, 11))
        using (var brush = new SolidBrush(Theme.Lerp(Color.FromArgb(150, 80, 70, 110), Theme.Pink, k)))
            g.FillPath(brush, path);
        float knob = track.X + 3 + k * (track.Width - 22);
        using (var white = new SolidBrush(Color.White)) g.FillEllipse(white, knob, track.Y + 3, 16, 16);
        using var brushText = new SolidBrush(Enabled ? Theme.Text : Theme.Muted);
        using var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(Text, Font, brushText, new RectangleF(52, 0, Width - 52, Height), format);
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
            if (_cover != null) Stage.Cover(g, _cover, art);
            else
            {
                using var brush = new LinearGradientBrush(art, Theme.FromName(Game.Name), Theme.Back, 60f);
                g.FillRectangle(brush, art);
                using var big = Theme.Display(34f);
                Theme.Centre(g, Theme.Initials(Game.Name), big, Color.FromArgb(230, 255, 255, 255), art);
            }
            g.ResetClip();
            if (Game.Favorite)
            {
                using var star = Theme.Ui(13f, FontStyle.Bold);
                Theme.Centre(g, "★", star, Theme.Orange, new RectangleF(art.Right - 34, art.Y + 6, 28, 26));
            }
            using var edge = new Pen(Picked ? Theme.Pink : Theme.Lerp(Theme.Line, Theme.Pink, _h), Picked ? 3f : 1.5f);
            g.DrawPath(edge, path);
        }
        using var nameFont = Theme.Ui(10.5f, FontStyle.Bold);
        TextRenderer.DrawText(g, Game.Name, nameFont, new Rectangle(2, Height - 48, Width - 4, 22), Theme.Text, Theme.Ink, TextFormatFlags.EndEllipsis);
        using var small = Theme.Ui(8.5f);
        var when = Game.LastPlayedUtc.HasValue ? Game.LastPlayedUtc.Value.ToLocalTime().ToString("dd/MM") : "";
        TextRenderer.DrawText(g, Game.LaunchCount > 0 ? $"{Game.LaunchCount}× · {when}" : "—", small, new Rectangle(2, Height - 26, Width - 4, 20), Theme.Muted, Theme.Ink, TextFormatFlags.EndEllipsis);
    }
}

/// <summary>A game in the icon rail: its cover or initials in a rounded square.</summary>
internal sealed class RailButton : Control, IAnimated
{
    private bool _hover;
    private float _h;
    private readonly Image? _cover;
    public string Initials { get; set; } = "";
    public bool Picked { get; set; }
    public string Badge { get; set; } = "";

    public RailButton(Image? cover = null)
    {
        _cover = cover;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(56, 56);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Anim.Run(this); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Anim.Run(this); base.OnMouseLeave(e); }
    protected override void Dispose(bool disposing) { if (disposing) _cover?.Dispose(); base.Dispose(disposing); }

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
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using var path = Theme.Round(r, 14);
        using (var fill = new SolidBrush(Picked ? Color.FromArgb(200, Theme.CardHover) : Theme.Lerp(Color.FromArgb(0, Theme.Card), Color.FromArgb(180, Theme.Card), _h))) g.FillPath(fill, path);
        if (_cover != null)
        {
            var inner = RectangleF.Inflate(r, -6, -6);
            using var ip = Theme.Round(inner, 9);
            g.SetClip(ip);
            Stage.Cover(g, _cover, inner);
            g.ResetClip();
        }
        else
        {
            using var f = Theme.Ui(Initials.Length > 1 ? 12f : 17f, FontStyle.Bold);
            Theme.Centre(g, Initials, f, Picked || _h > 0.5f ? Theme.Text : Theme.Muted, r);
        }
        if (Picked || _h > 0)
        {
            using var pen = new Pen(Picked ? Theme.Pink : Theme.Lerp(Theme.Line, Theme.Pink, _h), Picked ? 1.8f : 1.2f);
            g.DrawPath(pen, path);
        }
        if (Badge.Length > 0)
        {
            using var bf = Theme.Ui(6.5f, FontStyle.Bold);
            Theme.Centre(g, Badge, bf, Theme.Orange, new RectangleF(Width - 24, Height - 20, 20, 14));
        }
    }
}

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

/// <summary>One option row: its label and its box of choices (text, value).</summary>
internal sealed class OptionRow
{
    public string[] Keys = [];
    public ComboBox Box = new();
    public (string Text, string Value)[] Choices = [];

    public string? Value => Box.SelectedIndex >= 0 && Box.SelectedIndex < Choices.Length ? Choices[Box.SelectedIndex].Value : null;

    public void Select(string? value)
    {
        int i = Array.FindIndex(Choices, c => c.Value == value);
        Box.SelectedIndex = i;
    }
}

public sealed class MainForm : Form
{
    private const string Version = "v3.3.2";
    private const string ReleasesUrl = "https://github.com/0moonknight/BR_Matport-VI_Nvidia_AMD/releases";
    // Shaders the play script leaves out (VICTORY_LEAVE_OUT): with only the heat haze left out, the
    // faces' mesh relocation runs and faces sit where they belong (a little slower).
    private const string HeatHazeOnly = "731a39171b568298";
    // Keys of victory-settings.txt this launcher owns; every other line is kept as it is.
    private static readonly string[] Owned =
    [
        "VICTORY_MENU_RES", "VICTORY_MENU_FPS", "VICTORY_TEXTURE_ROOM_PERCENT", "VICTORY_LEVELS_ON_DEMAND",
        "VICTORY_MNK", "VICTORY_LEAVE_OUT", "VICTORY_WATER_LIGHT",
    ];

    private readonly LauncherSettings _settings = SettingsStore.Load();
    private GameEntry? _selected;
    private readonly Stage _stage = new() { Dock = DockStyle.Fill };
    private readonly List<PillButton> _tabs = [];
    private readonly List<List<Control>> _pages = [[], [], [], [], [], []];
    private int _page;
    private readonly ComboBox _language = new();
    private readonly PillButton _gear = new() { Icon = "⚙", Text = "", Size = new Size(58, 58), Radius = 14 };
    private readonly PillButton _prev = new() { Icon = "‹", Text = "", Size = new Size(40, 40), Radius = 20 };
    private readonly PillButton _nextSlide = new() { Icon = "›", Text = "", Size = new Size(40, 40), Radius = 20 };
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 2000 };
    private bool _gameRunning;

    // Home
    private readonly GlassCard _homeCard = new() { Accent = true };
    private readonly Caption _kicker = new(8.5f, FontStyle.Bold, Theme.Orange);
    private readonly SunsetTitle _title = new();
    private readonly Caption _subtitle = new(11f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _seriesX = new() { Size = new Size(150, 40), Radius = 10 };
    private readonly PillButton _seriesS = new() { Size = new Size(150, 40), Radius = 10 };
    private readonly PillButton _play = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Radius = 14, Size = new Size(250, 60), Icon = "▶" };
    private readonly PillButton _settingsBtn = new() { Icon = "⚙", Size = new Size(150, 52), Radius = 12 };
    private readonly Toggle _modMenu = new() { Width = 300 };
    private readonly PillButton[] _steps = [new() { Static = true }, new() { Static = true }, new() { Static = true }];
    private readonly Caption _summary = new(10f, FontStyle.Regular, Theme.Muted);
    private readonly GlassCard _statusCard = new();
    private readonly Caption[] _statusKey = [new(8.5f, FontStyle.Regular, Theme.Muted), new(8.5f, FontStyle.Regular, Theme.Muted), new(8.5f, FontStyle.Regular, Theme.Muted), new(8.5f, FontStyle.Regular, Theme.Muted)];
    private readonly Caption[] _statusValue = [new(10.5f, FontStyle.Bold), new(10.5f, FontStyle.Bold), new(10.5f, FontStyle.Bold), new(10.5f, FontStyle.Bold)];
    private readonly PillButton _updates = new() { Icon = "↗", Size = new Size(200, 40), Radius = 10 };
    // "Ajude o projeto": the project's Pix QR code and its copy-and-paste code.
    private readonly GlassCard _pixCard = new() { Radius = 18, Accent = true };
    private readonly PictureBox _pixQr = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Caption _pixTitle = new(13f, FontStyle.Bold | FontStyle.Italic, Theme.Text);
    private readonly Caption _pixNote = new(8.5f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _pixCopy = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Radius = 10, Icon = "⧉" };

    // Performance and graphics
    private readonly GlassCard _perfCard = new() { Accent = true };
    private readonly Caption _perfTitle = new(20f, FontStyle.Bold), _perfNote = new(9.5f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _perfList = new() { AutoScroll = true, BackColor = Theme.Ink };
    private readonly PillButton _perfSave = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(170, 44), Radius = 12 };
    private readonly PillButton _warm = new() { Icon = "⚡", Size = new Size(210, 44), Radius = 12 };
    private readonly GlassCard _gfxCard = new() { Accent = true };
    private readonly Caption _gfxTitle = new(20f, FontStyle.Bold), _gfxNote = new(9.5f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _gfxList = new() { AutoScroll = true, BackColor = Theme.Ink };
    private readonly PillButton[] _presets = [new(), new(), new(), new()];
    private readonly PillButton _gfxSave = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(170, 44), Radius = 12 };
    private readonly List<OptionRow> _perf = [];
    private readonly List<OptionRow> _gfx = [];
    private OptionRow? _console, _res, _tex, _dlss, _fg, _fgType, _fps, _mnk, _faces, _water, _preload;

    // Library, tools, help
    private readonly GlassCard _libCard = new() { Accent = true };
    private readonly Caption _libTitle = new(20f, FontStyle.Bold);
    private readonly FlowLayoutPanel _grid = new() { AutoScroll = true, BackColor = Theme.Ink, Padding = new Padding(12) };
    private readonly TextBox _search = new() { BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Card, ForeColor = Theme.Text };
    private readonly PillButton _add = new() { Icon = "+", Size = new Size(170, 42), Radius = 10 };
    private readonly PillButton _favorite = new() { Size = new Size(140, 42), Radius = 10 };
    private readonly PillButton _remove = new() { Icon = "✕", Size = new Size(130, 42), Radius = 10, Ink = Theme.Red };
    private readonly PillButton _editGame = new() { Icon = "✎", Size = new Size(130, 42), Radius = 10 };
    private readonly GlassCard _toolsCard = new() { Accent = true };
    private readonly Caption _toolsTitle = new(20f, FontStyle.Bold), _toolsNote = new(10f, FontStyle.Regular, Theme.Muted);
    private readonly List<PillButton> _toolButtons = [];
    private readonly GlassCard _helpCard = new() { Accent = true };
    private readonly Caption _helpTitle = new(20f, FontStyle.Bold), _helpNote = new(10.5f, FontStyle.Regular, Theme.Muted);

    private bool English => _settings.Language == "en";
    private string T(string pt, string en) => English ? en : pt;

    public MainForm()
    {
        Text = "BRA VIce";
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
        _stage.Resize += (_, _) => LayoutAll();
        _stage.SlideChanged += (_, _) => _stage.Invalidate(new Rectangle(_stage.Width - 400, _stage.Height - 60, 400, 60));
        _watch.Tick += (_, _) => WatchGame();
        _watch.Start();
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
        _stage.Paused = _gameRunning || WindowState == FormWindowState.Minimized;
    }

    /// <summary>
    /// The game is the visible runtime process, not every helper named victory.exe.
    /// Warm/preload workers can briefly use the same executable name without a game window.
    /// </summary>
    private bool IsGameWindowOpen()
    {
        string? expected = RuntimePath;
        foreach (var process in Process.GetProcessesByName("victory"))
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
        if (running != _gameRunning) { _gameRunning = running; RefreshHome(); }
        _stage.Paused = _gameRunning || WindowState == FormWindowState.Minimized;
    }

    // ---- first start: the port's folder, then the game's executable ---------------------------

    private void Setup(bool force)
    {
        if (force || FindRepositoryRoot() == null)
        {
            MessageBox.Show(this, T(
                "Bem-vindo ao BRA VIce!\n\nPrimeiro, escolha a pasta do port (Matport VI): a que tem a pasta \"scripts\" dentro.",
                "Welcome to BRA VIce!\n\nFirst, pick the port's folder (Matport VI): the one with the \"scripts\" folder inside."),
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
                DlssMode = Gpu.DlssPossible ? "performance" : "off",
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
        string[] icons = ["⌂", "⚡", "◐", "▦", "⚒", "?"];
        for (int i = 0; i < icons.Length; i++)
        {
            int page = i;
            var b = new PillButton { Icon = icons[i], Size = new Size(126, 44), Radius = 12, Font = Theme.Ui(9.5f, FontStyle.Bold) };
            b.Click += (_, _) => ShowPage(page);
            _tabs.Add(b);
            _stage.Controls.Add(b);
        }
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.FlatStyle = FlatStyle.Flat;
        _language.BackColor = Theme.Card;
        _language.ForeColor = Theme.Text;
        _language.Font = Theme.Ui(10f, FontStyle.Bold);
        _language.Items.AddRange(["🌐 Português (Brasil)", "🌐 English"]);
        _language.SelectedIndex = English ? 1 : 0;
        _language.Width = 200;
        _language.SelectedIndexChanged += (_, _) =>
        {
            var wanted = _language.SelectedIndex == 1 ? "en" : "pt-BR";
            if (_settings.Language == wanted) return;
            SaveOptions(false);
            _settings.Language = wanted; Save(); ApplyLanguage();
        };
        _stage.Controls.Add(_language);
        _gear.Click += (_, _) => ShowPage(4);
        _stage.Controls.Add(_gear);
        _prev.Click += (_, _) => _stage.Next(-1);
        _nextSlide.Click += (_, _) => _stage.Next(1);
        _stage.Controls.Add(_prev);
        _stage.Controls.Add(_nextSlide);
    }

    private void RefreshRail()
    {
        foreach (var old in _stage.Controls.OfType<RailButton>().ToList()) { _stage.Controls.Remove(old); old.Dispose(); }
        int y = 20;
        foreach (var game in _settings.Games.OrderByDescending(g => g.IsMatport).ThenByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayedUtc).Take(9))
        {
            var b = new RailButton(GameCard.LoadCover(game.CoverPath))
            {
                Initials = game.IsMatport ? "VI" : Theme.Initials(game.Name),
                Picked = ReferenceEquals(game, _selected),
                Badge = game.IsMatport ? "★" : "",
                Location = new Point(15, y),
            };
            b.Click += (_, _) => { Select(game); ShowPage(0); };
            _stage.Controls.Add(b);
            y += 66;
        }
        var add = new RailButton { Initials = "+", Location = new Point(15, y) };
        add.Click += (_, _) => AddGame();
        _stage.Controls.Add(add);
    }

    private void ShowPage(int page)
    {
        if (_page == 1 || _page == 2) SaveOptions(false);
        _page = page;
        _stage.SuspendLayout();
        for (int i = 0; i < _pages.Count; i++)
            foreach (var c in _pages[i]) c.Visible = i == page;
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Active = i == page;
            _tabs[i].Ink = i == page ? Theme.Text : Theme.Muted;
            _tabs[i].Invalidate();
        }
        _stage.ResumeLayout();
        if (page == 0) RefreshHome();
        if (page == 1 || page == 2) LoadOptions();
        if (page == 3) RefreshGames();
    }

    private void LayoutAll()
    {
        int w = _stage.ClientSize.Width, h = _stage.ClientSize.Height;
        if (w < 400 || h < 300) return;
        int left = Stage.RailWidth + 28, top = Stage.TopHeight + 22, right = w - 28, bottom = h - 24;
        for (int i = 0; i < _tabs.Count; i++) _tabs[i].Location = new Point(left + i * 132, 20);
        _language.Location = new Point(right - _language.Width, 28);
        _gear.Location = new Point(14, h - 76);
        _nextSlide.Location = new Point(right - 40, bottom - 40);
        _prev.Location = new Point(right - 86, bottom - 40);

        // Home: the card on the left, the art shows on the right.
        int cardW = Math.Min(720, (right - left) * 58 / 100);
        int statusH = 92;
        _homeCard.SetBounds(left, top, cardW, bottom - top - statusH - 16);
        _statusCard.SetBounds(left, bottom - statusH, cardW, statusH);
        int cw = _homeCard.Width, ch = _homeCard.Height;
        _kicker.SetBounds(36, 30, cw - 72, 20);
        _title.SetBounds(30, 52, cw - 60, 78);
        _subtitle.SetBounds(38, 130, cw - 76, 24);
        _seriesX.Location = new Point(34, 170);
        _seriesS.Location = new Point(_seriesX.Right + 6, 170);
        _summary.SetBounds(38, 222, cw - 76, 44);
        _play.Location = new Point(34, 272);
        _settingsBtn.Location = new Point(_play.Right + 12, 276);
        _modMenu.Location = new Point(38, 348);
        for (int i = 0; i < _steps.Length; i++) { _steps[i].Size = new Size((cw - 80) / 3, 46); _steps[i].Location = new Point(34 + i * ((cw - 80) / 3 + 6), Math.Max(392, ch - 74)); }
        int q = cw / 4;
        for (int i = 0; i < 4; i++)
        {
            _statusKey[i].SetBounds(i * q + 24, 20, q - 30, 18);
            _statusValue[i].SetBounds(i * q + 24, 44, q - 30, 24);
        }
        _updates.Location = new Point(right - _updates.Width, top);
        // Bottom right, over the art, above the slide dots.
        _pixCard.SetBounds(right - 340, bottom - 64 - 168, 340, 168);
        _pixQr.SetBounds(16, 18, 132, 132);
        _pixTitle.SetBounds(162, 20, 170, 28);
        _pixNote.SetBounds(164, 50, 168, 54);
        _pixCopy.SetBounds(160, 108, 166, 42);

        // Full-width cards for the other pages.
        foreach (var card in new[] { _perfCard, _gfxCard, _libCard, _toolsCard, _helpCard }) card.SetBounds(left, top, right - left - 110, bottom - top);
        int pw = _perfCard.Width, ph = _perfCard.Height;
        // The titles leave the top right to the buttons (a see-through label over them hid them).
        _perfSave.Location = new Point(pw - _perfSave.Width - 28, 26);
        _warm.Location = new Point(_perfSave.Left - _warm.Width - 12, 26);
        _perfTitle.SetBounds(30, 24, Math.Max(200, _warm.Left - 50), 40);
        _perfNote.SetBounds(32, 66, Math.Max(200, _warm.Left - 50), 22);
        _perfList.SetBounds(28, 100, pw - 56, ph - 124);
        _gfxSave.Location = new Point(pw - _gfxSave.Width - 28, 26);
        _gfxTitle.SetBounds(30, 24, Math.Max(200, _gfxSave.Left - 50), 40);
        _gfxNote.SetBounds(32, 66, Math.Max(200, _gfxSave.Left - 50), 22);
        for (int i = 0; i < _presets.Length; i++) { _presets[i].Size = new Size(160, 40); _presets[i].Location = new Point(28 + i * 168, 100); }
        _gfxList.SetBounds(28, 152, pw - 56, ph - 176);
        _search.SetBounds(30, 76, 260, 30);
        _add.Location = new Point(pw - _add.Width - 28, 20);
        _remove.Location = new Point(_add.Left - _remove.Width - 10, 20);
        _favorite.Location = new Point(_remove.Left - _favorite.Width - 10, 20);
        _editGame.Location = new Point(_favorite.Left - _editGame.Width - 10, 20);
        _libTitle.SetBounds(30, 24, Math.Max(160, Math.Min(400, _editGame.Left - 40)), 40);
        _grid.SetBounds(28, 120, pw - 56, ph - 144);
        _toolsTitle.SetBounds(30, 24, Math.Max(200, pw - 260), 40);
        for (int i = 0; i < _toolButtons.Count; i++) _toolButtons[i].Location = new Point(30 + (i % 3) * 300, 90 + (i / 3) * 70);
        _toolsNote.SetBounds(32, 90 + ((_toolButtons.Count + 2) / 3) * 70 + 10, pw - 64, ph - 300);
        _helpTitle.SetBounds(30, 24, pw - 60, 40);
        _helpNote.SetBounds(32, 80, pw - 64, ph - 110);
        RefreshRail();
    }

    // ---- home ---------------------------------------------------------------------------------

    private void BuildHome()
    {
        _homeCard.Controls.AddRange([_kicker, _title, _subtitle, _seriesX, _seriesS, _summary, _play, _settingsBtn, _modMenu]);
        _homeCard.Controls.AddRange(_steps);
        foreach (var s in _steps) { s.Font = Theme.Ui(9f, FontStyle.Bold); s.Cursor = Cursors.Default; }
        _seriesX.Click += (_, _) => SetConsole("series-x");
        _seriesS.Click += (_, _) => SetConsole("series-s");
        _play.Font = Theme.Ui(14f, FontStyle.Bold | FontStyle.Italic);
        _play.Click += (_, _) => LaunchSelected();
        _settingsBtn.Click += (_, _) => ShowPage(1);
        _modMenu.Changed += (_, _) => { if (_selected != null) { _selected.ModMenu = _modMenu.On; Save(); RefreshHome(); } };
        _statusCard.Controls.AddRange(_statusKey);
        _statusCard.Controls.AddRange(_statusValue);
        _updates.Click += (_, _) => OpenUrl(ReleasesUrl);
        Add(0, _homeCard);
        Add(0, _statusCard);
        Add(0, _updates);
        _pixQr.Image = Pix.Qr();
        _pixCard.Controls.AddRange([_pixQr, _pixTitle, _pixNote, _pixCopy]);
        _pixCopy.Font = Theme.Ui(9.5f, FontStyle.Bold);
        _pixCopy.Click += (_, _) =>
        {
            try { Clipboard.SetText(Pix.Payload); } catch { return; }
            _pixCopy.Text = T("Copiado!", "Copied!");
            var back = new System.Windows.Forms.Timer { Interval = 2000 };
            back.Tick += (_, _) => { back.Stop(); back.Dispose(); _pixCopy.Text = T("Copiar Pix", "Copy Pix"); };
            back.Start();
        };
        Add(0, _pixCard);
    }

    private string? RuntimePath => FindRepositoryRoot() is { } root ? Path.Combine(root, "target", "release", "victory.exe") : null;
    private static string PreloadMarker => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "cache-nv9", "matport-preload-ok.txt");

    /// <summary>
    /// Whether the last finished preload was for this runtime: the play script writes its key
    /// ("layer &lt;bytes&gt; &lt;ticks&gt; | game … | driver … | …") to the marker only once the preload
    /// ends well. A marker of another runtime (an older download, another folder) is no
    /// preparation of this one, so the status says so rather than "prepared".
    /// </summary>
    private static bool ShadersPreparedFor(string runtimePath)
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

    private void RefreshHome()
    {
        var game = _selected;
        bool matport = game?.IsMatport == true;
        bool root = FindRepositoryRoot() != null;
        bool runtime = RuntimePath is { } rp && File.Exists(rp);
        bool shaders = runtime && ShadersPreparedFor(RuntimePath!);
        _kicker.Text = matport ? T("◆  LEONIDA  ·  VICE CITY  ·  MATPORT VI", "◆  LEONIDA  ·  VICE CITY  ·  MATPORT VI") : T("◆  BIBLIOTECA DE JOGOS", "◆  GAME LIBRARY");
        _title.Text = game == null ? "BRA VIce" : matport ? "GTA VI" : game.Name;
        _subtitle.Text = matport ? T($"Xbox Series no PC  ·  {Gpu.Main}", $"Xbox Series on PC  ·  {Gpu.Main}") : game == null ? T("Comece escolhendo a pasta do port e o jogo.", "Start by picking the port folder and the game.") : T("Jogo de PC", "PC game");
        _seriesX.Visible = _seriesS.Visible = matport;
        _modMenu.Visible = matport;
        foreach (var s in _steps) s.Visible = matport;
        _settingsBtn.Visible = matport;
        _play.Visible = game != null;
        if (matport)
        {
            bool s = game!.ConsoleProfile == "series-s";
            _seriesX.Active = !s; _seriesS.Active = s;
            _seriesX.Ink = s ? Theme.Muted : Theme.Text; _seriesS.Ink = s ? Theme.Text : Theme.Muted;
            _seriesX.Invalidate(); _seriesS.Invalidate();
            _modMenu.On = game.ModMenu;
            string dlss = Gpu.DlssPossible ? (game.DlssMode == "off" ? T("DLSS desligado", "DLSS off") : "DLSS " + game.DlssMode) : T("upscaler do jogo", "game's upscaler");
            string fg = Gpu.DlssPossible && game.FrameGeneration ? T($"geração de quadros {game.FrameGenerationMultiplier}x", $"frame generation {game.FrameGenerationMultiplier}x") : T("sem geração de quadros", "no frame generation");
            _summary.Text = _gameRunning
                ? T("O jogo está aberto. O lançador descansa para não pesar.", "The game is running. The launcher rests so it does not weigh on it.")
                : T($"{dlss}  ·  {fg}. Um clique em JOGAR: tudo é preparado antes do jogo abrir.", $"{dlss}  ·  {fg}. One click on PLAY: everything is prepared before the game opens.");
            SetStep(0, T("Runtime", "Runtime"), runtime);
            SetStep(1, "Shaders", shaders);
            SetStep(2, T("Jogar", "Play"), _gameRunning);
        }
        else _summary.Text = game == null ? T("Clique em ⚙ e escolha a pasta do port e o game_scarlett_master.exe.", "Click ⚙ and pick the port folder and game_scarlett_master.exe.") : "";
        _play.Text = _gameRunning ? T("JOGANDO…", "PLAYING…") : T("JOGAR", "PLAY");
        _play.Enabled = !_gameRunning;
        var card = Gpu.Main.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon(TM) ", "Radeon ").Replace("AMD Radeon ", "Radeon ");
        _statusValue[0].Text = card.Length > 18 ? card[..18] + "…" : card;
        _statusValue[1].Text = !root ? T("PASTA?", "FOLDER?") : runtime ? T("PRONTO", "READY") : T("NO 1º JOGO", "ON FIRST PLAY");
        _statusValue[2].Text = shaders ? T("PREPARADOS", "PREPARED") : T("NO 1º JOGO", "ON FIRST PLAY");
        _statusValue[3].Text = _gameRunning ? T("JOGANDO", "PLAYING") : Version;
        _statusValue[1].ForeColor = runtime ? Theme.Green : Theme.Text;
        _statusValue[2].ForeColor = shaders ? Theme.Green : Theme.Text;
        _statusValue[3].ForeColor = _gameRunning ? Theme.Green : Theme.Text;
        RefreshRail();
        _homeCard.Invalidate(true);
        _statusCard.Invalidate(true);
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
        var name = new Label { Text = label.ToUpperInvariant(), Left = 18, Top = y + 9, Width = 330, Height = 22, ForeColor = Theme.Muted, BackColor = Theme.Ink, Font = Theme.Ui(9f, FontStyle.Bold) };
        var box = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text,
            Left = 360, Top = y + 4, Width = 420, Font = Theme.Ui(10f),
        };
        box.Items.AddRange(choices.Select(c => (object)c.Item1).ToArray());
        into.Controls.Add(name);
        into.Controls.Add(box);
        var row = new OptionRow { Keys = keys, Box = box, Choices = choices };
        rows.Add(row);
        y += 42;
        return row;
    }

    private void Section(Panel into, string text, ref int y)
    {
        into.Controls.Add(new Label { Text = text, Left = 16, Top = y + 12, Width = 900, Height = 24, ForeColor = Theme.Pink, BackColor = Theme.Ink, Font = Theme.Ui(10.5f, FontStyle.Bold | FontStyle.Italic) });
        y += 44;
    }

    private void BuildPerformance()
    {
        _perfCard.Controls.AddRange([_perfTitle, _perfNote, _perfSave, _warm, _perfList]);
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
        _console = Row(_perfList, _perf, "Console", ref y, [],
            (T("Xbox Series S  (recomendado, mais leve)", "Xbox Series S  (recommended, lighter)"), "series-s"),
            (T("Xbox Series X  (mais pesado)", "Xbox Series X  (heavier)"), "series-x"));
        _res = Row(_perfList, _perf, T("Resolução (Series X)", "Resolution (Series X)"), ref y, [],
            (T("1440p nativo", "1440p native"), "1440"), ("1080p → 1440p", "1080to1440"), ("4K  (3840 x 2160)", "4k"));
        _dlss = Row(_perfList, _perf, "DLSS", ref y, [],
            (T("DLAA  (melhor imagem)", "DLAA  (best picture)"), "dlaa"), (T("Qualidade", "Quality"), "quality"), (T("Equilibrado", "Balanced"), "balanced"),
            (T("Desempenho  (recomendado)", "Performance  (recommended)"), "performance"), (T("Desligado  (upscaler do jogo)", "Off  (game's upscaler)"), "off"));
        _fg = Row(_perfList, _perf, T("Geração de quadros", "Frame generation"), ref y, [],
            (T("Desligada", "Off"), "0"), (T("2x  (recomendado)", "2x  (recommended)"), "2"), ("3x  (RTX 50)", "3"), ("4x  (RTX 50)", "4"));
        _fgType = Row(_perfList, _perf, T("Tipo de geração", "Frame generation type"), ref y, [],
            (T("Automático", "Automatic"), "auto"), ("NVIDIA DLSS", "dlss"), (T("AMD FSR 3  (só 2x)", "AMD FSR 3  (2x only)"), "fsr"));
        _fps = Row(_perfList, _perf, T("Limite de FPS", "FPS cap"), ref y, [],
            (T("Sem limite  (recomendado)", "No cap  (recommended)"), "1000"), ("60", "60"), (T("30  (o do jogo)", "30  (the game's own)"), "30"));
        Section(_perfList, T("TEXTURAS E MEMÓRIA", "TEXTURES AND MEMORY"), ref y);
        _tex = Row(_perfList, _perf, T("Texturas", "Textures"), ref y, [],
            (T("Alta  (recomendado)", "High  (recommended)"), "high"),
            (T("Média  (placas de 6 GB; texturas podem atrasar)", "Medium  (6 GB cards; textures may come late)"), "medium"),
            (T("Baixa  (não use: áreas na sombra ficam pretas)", "Low  (do not use: shaded areas turn black)"), "low"));
        Section(_perfList, T("CORREÇÕES E CONTROLES", "FIXES AND CONTROLS"), ref y);
        _faces = Row(_perfList, _perf, T("Corrigir rostos", "Fix faces"), ref y, [],
            (T("Desligado  (mais rápido)", "Off  (faster)"), "off"), (T("Ligado  (rostos no lugar certo, um pouco mais lento)", "On  (faces in place, a little slower)"), "on"));
        _water = Row(_perfList, _perf, T("Luz da água", "Water light"), ref y, [],
            (T("Ligada  (recomendado)", "On  (recommended)"), "on"), (T("Desligada  (se aparecerem blocos pretos)", "Off  (if black blocks show)"), "off"));
        _mnk = Row(_perfList, _perf, T("Teclado e mouse", "Keyboard and mouse"), ref y, [],
            (T("Ligado", "On"), "on"), (T("Desligado  (só controle)", "Off  (controller only)"), "off"));
        _preload = Row(_perfList, _perf, T("Preparar shaders", "Prepare shaders"), ref y, [],
            (T("Automático  (só na 1ª vez de cada versão)", "Automatic  (only the first time per version)"), "auto"),
            (T("Sempre antes de abrir", "Always before opening"), "always"), (T("Nunca", "Never"), "never"));
        _perfList.Controls.Add(new Label { Left = 16, Top = y + 10, Width = 860, Height = 60, ForeColor = Theme.Muted, BackColor = Theme.Ink, Font = Theme.Ui(9f),
            Text = Gpu.DlssPossible
                ? T("Valem na próxima vez que você clicar em JOGAR (que também salva). 3x e 4x pedem uma RTX 50.", "They apply the next time you click PLAY (which also saves). 3x and 4x need an RTX 50.")
                : T($"{Gpu.Main}: DLSS e geração de quadros só rodam em NVIDIA; ficam desligados.", $"{Gpu.Main}: DLSS and frame generation run on NVIDIA only; they stay off.") });
        if (!Gpu.DlssPossible) { _dlss.Box.Enabled = _fg.Box.Enabled = _fgType.Box.Enabled = false; }
        _perfList.ResumeLayout();
    }

    private void BuildGraphics()
    {
        _gfxCard.Controls.AddRange([_gfxTitle, _gfxNote, _gfxSave, _gfxList]);
        _gfxSave.BringToFront();
        _gfxCard.Controls.AddRange(_presets);
        for (int i = 0; i < _presets.Length; i++) { int n = i; _presets[i].Click += (_, _) => Preset(n); _presets[i].Font = Theme.Ui(9.5f, FontStyle.Bold | FontStyle.Italic); }
        _presets[0].Fill = Color.FromArgb(160, 90, 30, 70);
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
        Section(_gfxList, T("DISTÂNCIA E DETALHE  ·  o que mais pesa no processador", "DISTANCE AND DETAIL  ·  what loads the CPU the most"), ref y);
        Row(_gfxList, _gfx, T("Distância de detalhe", "Level of detail distance"), ref y, ["lodScale"],
            C("0,50", "0.500000", max), C("0,60", "0.600000"), C("0,75", "0.750000"), C("0,85", "0.850000"), C("1,00", "1.000000", orig), C("1,25", "1.250000", heavy));
        Row(_gfxList, _gfx, T("Corte de objetos pequenos", "Small object culling"), ref y, ["smallCullThreshold"],
            C("1,0", "1.000000", orig), C("1,5", "1.500000"), C("2,0", "2.000000"), C("3,0", "3.000000", max));
        Row(_gfxList, _gfx, T("Grama", "Grass"), ref y, ["grassLod"],
            C("0,3", "0.300000", max), C("0,5", "0.500000"), C("0,8", "0.800000", orig), C("1,0", "1.000000"));
        Row(_gfxList, _gfx, T("Árvores com tesselação", "Tree tessellation"), ref y, ["treeTessellationEnabled"],
            C(off, "false", orig), C(on, "true", heavy));
        Row(_gfxList, _gfx, T("Danos nos veículos", "Vehicle damage"), ref y, ["damageModelsEnabled"],
            C(on, "true", orig), C(off, "false", light));
        Row(_gfxList, _gfx, T("Resolução de decalques", "Decal resolution"), ref y, ["decorationResolutionShift"],
            C(T("Alta", "High"), "0"), C(T("Média", "Medium"), "1", orig), C(T("Baixa", "Low"), "2", light));
        Section(_gfxList, T("SOMBRAS E EFEITOS", "SHADOWS AND EFFECTS"), ref y);
        Row(_gfxList, _gfx, T("Sombras de partículas", "Particle shadows"), ref y, ["shadowParticleShadows"],
            C(onF, "true", orig), C(offF, "false", light));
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
            C("5", "5", orig), C("10", "10", T("chegam mais rápido", "arrive faster")), C("20", "20"));
        _gfxList.ResumeLayout();
    }

    /// <summary>The game's own settings file (storage\settings\settings.xml under the title's data folder).</summary>
    private static string? GameSettingsFile()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data");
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

    private string? PortSettingsFile => FindRepositoryRoot() is { } root ? Path.Combine(root, "victory-settings.txt") : null;

    private Dictionary<string, string> ReadPortSettings()
    {
        var map = new Dictionary<string, string>();
        var f = PortSettingsFile;
        if (f == null || !File.Exists(f)) return map;
        foreach (var line in File.ReadAllLines(f))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && line.TrimStart().StartsWith("VICTORY_")) map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return map;
    }

    /// <summary>What the boxes show: the game entry, the port's victory-settings.txt, the game's settings.xml.</summary>
    private void LoadOptions()
    {
        var game = _selected?.IsMatport == true ? _selected : _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (_console == null) return;
        var saved = ReadPortSettings();
        string Get(string k, string d) => saved.TryGetValue(k, out var v) ? v : d;
        _console.Select(game?.ConsoleProfile ?? "series-s");
        _res!.Select(Get("VICTORY_MENU_RES", "1440"));
        _dlss!.Select(Gpu.DlssPossible ? game?.DlssMode ?? "performance" : "off");
        _fg!.Select(Gpu.DlssPossible && game?.FrameGeneration == true ? Math.Clamp(game.FrameGenerationMultiplier, 2, 4).ToString() : "0");
        _fgType!.Select(game?.FrameGenerationType ?? "auto");
        _fps!.Select(Get("VICTORY_MENU_FPS", "1000") is "60" or "30" ? Get("VICTORY_MENU_FPS", "1000") : "1000");
        _tex!.Select(Get("VICTORY_LEVELS_ON_DEMAND", "") == "1" ? "low" : Get("VICTORY_TEXTURE_ROOM_PERCENT", "") == "75" ? "medium" : "high");
        _faces!.Select(Get("VICTORY_LEAVE_OUT", "") == HeatHazeOnly ? "on" : "off");
        _water!.Select(Get("VICTORY_WATER_LIGHT", "") == "0" ? "off" : "on");
        _mnk!.Select(Get("VICTORY_MNK", "") == "1" ? "on" : "off");
        _preload!.Select(_settings.PreloadMode is "always" or "never" ? _settings.PreloadMode : "auto");

        var xmlFile = GameSettingsFile();
        if (xmlFile == null)
        {
            _gfxNote.Text = T("O arquivo de opções do jogo aparece depois da primeira vez que o jogo abre.", "The game's options file appears after the game's first start.");
            foreach (var r in _gfx) r.Box.Enabled = false;
            return;
        }
        string xml = File.ReadAllText(xmlFile);
        foreach (var r in _gfx)
        {
            var vals = r.Keys.Select(k => ReadXmlValue(xml, k)).ToArray();
            if (vals.Any(v => v == null)) { r.Box.Enabled = false; continue; }
            r.Box.Enabled = true;
            r.Select(string.Join(",", vals));
        }
        _gfxNote.Text = T("Arquivo: ", "File: ") + xmlFile;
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
                ["lodScale"] = "1.000000", ["smallCullThreshold"] = "1.000000", ["grassLod"] = "0.800000", ["treeTessellationEnabled"] = "false",
                ["damageModelsEnabled"] = "true", ["decorationResolutionShift"] = "1", ["shadowParticleShadows"] = "true", ["shadowLongShadows"] = "false",
                ["shadowAlphaTintedShadows"] = "false", ["ssroSampleCount"] = "2", ["volumetricsRaymarchResolutionUnclamped"] = "false",
                ["lensFlaresScreenResDivExponent"] = "2", ["motionBlur"] = "true", ["anisotropicFiltering"] = "0", ["sharpenEnabled"] = "true",
                ["sharpenIntensity"] = "1.000000", ["manualMipBias"] = "-1.500000", ["waterReflectionResX"] = "512,256", ["waterReflectionSSR"] = "true",
                ["maxTexUpgradesPerFrame"] = "5",
            },
        };
        foreach (var r in _gfx)
            if (r.Box.Enabled && sets[n].TryGetValue(r.Keys[0], out var v)) r.Select(v);
        _gfxNote.Text = T("Predefinição escolhida. Clique em SALVAR, ou em JOGAR, que salva antes de abrir.", "Preset picked. Click SAVE, or PLAY, which saves before opening.");
    }

    /// <summary>The boxes into the game entry, the port's victory-settings.txt and the game's settings.xml.</summary>
    private void SaveOptions(bool tell)
    {
        if (_console?.Value == null) return;
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (game != null)
        {
            game.ConsoleProfile = _console.Value ?? game.ConsoleProfile;
            if (Gpu.DlssPossible)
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
                lines.Add("VICTORY_MENU_RES=" + (_res!.Value ?? "1440"));
                lines.Add("VICTORY_MENU_FPS=" + (_fps!.Value ?? "1000"));
                // Textures. High: the play script's own share of the card. Medium: 75 %. Low: 70 % and only
                // the levels that are drawn get memory.
                if (_tex!.Value == "medium") lines.Add("VICTORY_TEXTURE_ROOM_PERCENT=75");
                if (_tex.Value == "low") { lines.Add("VICTORY_TEXTURE_ROOM_PERCENT=70"); lines.Add("VICTORY_LEVELS_ON_DEMAND=1"); }
                if (_mnk!.Value == "on") lines.Add("VICTORY_MNK=1");
                if (_faces!.Value == "on") lines.Add("VICTORY_LEAVE_OUT=" + HeatHazeOnly);
                if (_water!.Value == "off") lines.Add("VICTORY_WATER_LIGHT=0");
                File.WriteAllLines(f, lines);
            }
        }
        catch (Exception e) { problems.Add(e.Message); }

        var xmlFile = GameSettingsFile();
        if (xmlFile != null && _gfx.Count > 0)
        {
            if (Process.GetProcessesByName("victory").Length > 0) problems.Add(T("feche o jogo primeiro: ele grava as opções dele ao sair", "close the game first: it writes its options when it quits"));
            else
                try
                {
                    string bak = xmlFile + ".bak-matport-original";
                    if (!File.Exists(bak)) File.Copy(xmlFile, bak);
                    string xml = File.ReadAllText(xmlFile);
                    foreach (var r in _gfx)
                    {
                        if (!r.Box.Enabled || r.Value == null) continue;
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
        psi.ArgumentList.Add("-Dlss"); psi.ArgumentList.Add(Gpu.DlssPossible ? game.DlssMode : "off");
        psi.ArgumentList.Add("-Warm");
        try { Process.Start(psi); }
        catch (Exception e) { MessageBox.Show(this, e.Message, "BRA VIce"); }
    }

    // ---- library ------------------------------------------------------------------------------

    private void BuildLibrary()
    {
        _libCard.Controls.AddRange([_libTitle, _search, _add, _favorite, _remove, _editGame, _grid]);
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
        UpdateLibraryButtons();
    }

    private void UpdateLibraryButtons()
    {
        bool has = _selected != null;
        _favorite.Enabled = _remove.Enabled = _editGame.Enabled = has;
        _favorite.Icon = _selected?.Favorite == true ? "★" : "☆";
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

    private void Tool(string icon, Action click)
    {
        var b = new PillButton { Icon = icon, Size = new Size(286, 56), Radius = 12 };
        b.Click += (_, _) => click();
        _toolButtons.Add(b);
        _toolsCard.Controls.Add(b);
    }

    private void BuildTools()
    {
        _toolsCard.Controls.AddRange([_toolsTitle, _toolsNote]);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Tool("📁", () => { if (ChooseMatportRepository(quiet: false)) RefreshHome(); });
        Tool("🎮", () => PickGameExecutable());
        Tool("🖼", () =>
        {
            var dir = Path.Combine(local, "MatportVI", "backgrounds");
            Directory.CreateDirectory(dir);
            OpenFolder(dir);
        });
        Tool("⬇", () => RunDependencyScript("Get-NVIDIA-DLSS.cmd"));
        Tool("⬇", () => RunDependencyScript("Get-AMD-FSR.cmd"));
        Tool("🗎", () => OpenFolder(Path.Combine(local, "victory", "logs")));
        Tool("💾", () => OpenFolder(Path.Combine(local, "victory", "data", "7952987A", "saves")));
        Tool("↺", () => _stage.Reload());
        Tool("⟲", () => Setup(true));
        Add(4, _toolsCard);
    }

    private void BuildHelp()
    {
        _helpCard.Controls.AddRange([_helpTitle, _helpNote]);
        Add(5, _helpCard);
    }

    private void ApplyLanguage()
    {
        string[] tabs = [T("Início", "Home"), T("Desempenho", "Performance"), T("Gráficos", "Graphics"), T("Biblioteca", "Library"), T("Ferramentas", "Tools"), T("Ajuda", "Help")];
        for (int i = 0; i < _tabs.Count; i++) _tabs[i].Text = tabs[i];
        _settingsBtn.Text = T("Opções", "Options");
        _seriesX.Text = "Series X"; _seriesS.Text = "Series S";
        _modMenu.Text = T("Mod menu F11 (cheats)", "F11 mod menu (cheats)");
        _updates.Text = T("Buscar atualizações", "Check for updates");
        _pixTitle.Text = T("Ajude o projeto", "Support the project");
        _pixNote.Text = T("Pix de qualquer valor: aponte a câmera do app do banco ou copie o código.", "Pix (Brazil), any amount: scan with your bank app or copy the code.");
        _pixCopy.Text = T("Copiar Pix", "Copy Pix");
        string[] keys = [T("Placa de vídeo", "Graphics card"), "Runtime", "Shaders", T("Lançador", "Launcher")];
        for (int i = 0; i < 4; i++) _statusKey[i].Text = keys[i];
        _perfTitle.Text = T("Desempenho", "Performance");
        _perfNote.Text = T("Opções do port: imagem, texturas, correções e controles. JOGAR salva antes de abrir.", "Port options: picture, textures, fixes and controls. PLAY saves before opening.");
        _perfSave.Text = T("SALVAR", "SAVE");
        _warm.Text = T("COMPILAR SHADERS", "COMPILE SHADERS");
        _gfxTitle.Text = T("Gráficos do jogo", "Game graphics");
        string[] presets = [T("MÁXIMO FPS", "MAX FPS"), T("EQUILIBRADO", "BALANCED"), T("QUALIDADE", "QUALITY"), "ORIGINAL"];
        for (int i = 0; i < 4; i++) _presets[i].Text = presets[i];
        _gfxSave.Text = T("SALVAR", "SAVE");
        _libTitle.Text = T("Sua biblioteca", "Your library");
        _add.Text = T("Adicionar jogo", "Add game");
        _remove.Text = T("Remover", "Remove");
        _editGame.Text = T("Editar", "Edit");
        _toolsTitle.Text = T("Ferramentas", "Tools");
        string[] tools =
        [
            T("Pasta do port", "Port folder"), T("Executável do jogo", "Game executable"), T("Imagens de fundo", "Background images"),
            T("Baixar NVIDIA DLSS", "Get NVIDIA DLSS"), T("Baixar AMD FSR", "Get AMD FSR"), T("Abrir logs", "Open logs"),
            T("Abrir saves", "Open saves"), T("Recarregar imagens", "Reload images"), T("Configurar de novo", "Set up again"),
        ];
        for (int i = 0; i < _toolButtons.Count; i++) _toolButtons[i].Text = tools[i];
        _toolsNote.Text = T(
            $"Placa detectada: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}). Pasta do port: {FindRepositoryRoot() ?? "—"}\n\n" +
            "Imagens de fundo: ponha JPG ou PNG em \"Imagens de fundo\" (ou numa pasta backgrounds ao lado do lançador) e clique em Recarregar. Sem imagens, aparece o pôr do sol do próprio lançador.\n\n" +
            "NVIDIA: DLSS e geração de quadros (RTX 20 em diante; 3x/4x só RTX 50). AMD/Intel: o jogo usa o upscaler dele. Com 16 GB de RAM use Series S.",
            $"Detected card: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}). Port folder: {FindRepositoryRoot() ?? "—"}\n\n" +
            "Background images: put JPG or PNG files in \"Background images\" (or a backgrounds folder next to the launcher) and click Reload. Without images, the launcher's own sunset shows.\n\n" +
            "NVIDIA: DLSS and frame generation (RTX 20 and later; 3x/4x on RTX 50 only). AMD/Intel: the game uses its own upscaler. With 16 GB of RAM use Series S.");
        _helpTitle.Text = T("Ajuda", "Help");
        _helpNote.Text = T(
            "Na primeira vez, o BRA VIce pede a pasta do port e depois o game_scarlett_master.exe.\n\n" +
            "• Início: Series X ou S, mod menu e JOGAR. Um clique basta: o runtime e os shaders são preparados antes do jogo abrir, e só quando precisa.\n" +
            "• Desempenho: console, resolução, DLSS, geração de quadros, limite de FPS, texturas, rostos, luz da água, teclado e mouse, e COMPILAR SHADERS.\n" +
            "• Gráficos: as opções do próprio jogo, com Máximo FPS, Equilibrado, Qualidade e Original. O arquivo original fica guardado.\n" +
            "• No jogo: F1 opções, F3 FPS, F11 mod menu (se ligado). Enquanto o jogo roda, o lançador fica minimizado e parado para não pesar.\n\n" +
            "Problemas? Ferramentas → Abrir logs, e mande o log mais novo.",
            "On first start, BRA VIce asks for the port folder and then game_scarlett_master.exe.\n\n" +
            "• Home: Series X or S, mod menu and PLAY. One click is enough: the runtime and shaders are prepared before the game opens, only when needed.\n" +
            "• Performance: console, resolution, DLSS, frame generation, FPS cap, textures, faces, water light, keyboard and mouse, and COMPILE SHADERS.\n" +
            "• Graphics: the game's own options, with Max FPS, Balanced, Quality and Original. The original file is kept.\n" +
            "• In game: F1 options, F3 FPS, F11 mod menu (if on). While the game runs, the launcher stays minimised and idle so it does not weigh on it.\n\n" +
            "Problems? Tools → Open logs, and send the newest log.");
        if (_language.SelectedIndex != (English ? 1 : 0)) _language.SelectedIndex = English ? 1 : 0;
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
            DlssMode = Gpu.DlssPossible ? "performance" : "off",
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
                SaveOptions(false);
                LaunchMatport(game);
            }
            else Process.Start(new ProcessStartInfo { FileName = game.ExecutablePath, Arguments = game.Arguments, WorkingDirectory = Directory.Exists(game.WorkingDirectory) ? game.WorkingDirectory : Path.GetDirectoryName(game.ExecutablePath)!, UseShellExecute = true });
            game.LastPlayedUtc = DateTime.UtcNow; game.LaunchCount++;
            Save();
            // Out of the game's way: minimised and idle while it runs.
            WindowState = FormWindowState.Minimized;
            _stage.Paused = true;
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
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, WorkingDirectory = root };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(script);
        psi.ArgumentList.Add("-Exe"); psi.ArgumentList.Add(game.ExecutablePath);
        psi.ArgumentList.Add("-Build"); psi.ArgumentList.Add("release");
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        // DLSS and this layer's frame generation run on NVIDIA only (the script checks again).
        bool nvidia = Gpu.DlssPossible;
        psi.ArgumentList.Add("-Dlss");
        psi.ArgumentList.Add(!nvidia ? "off" : game.DlssMode is "off" or "quality" or "balanced" or "performance" or "dlaa" ? game.DlssMode : "quality");
        psi.ArgumentList.Add("-FgType");
        psi.ArgumentList.Add(game.FrameGenerationType is "auto" or "dlss" or "fsr" ? game.FrameGenerationType : "auto");
        psi.ArgumentList.Add(nvidia && game.FrameGeneration ? "-FrameGen" : "-NoFrameGen");
        psi.ArgumentList.Add("-FrameGenX");
        psi.ArgumentList.Add((game.FrameGenerationType == "fsr" ? 2 : Math.Clamp(game.FrameGenerationMultiplier, 2, 6)).ToString());
        if (game.ModMenu) psi.ArgumentList.Add("-Cheats");
        if (_settings.PreloadMode == "always") psi.ArgumentList.Add("-Preload");
        if (_settings.PreloadMode == "never") psi.ArgumentList.Add("-NoAutoPreload");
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

    private bool ChooseMatportRepository(bool quiet)
    {
        using var dialog = new FolderBrowserDialog { Description = T("Onde está a pasta do port (Matport VI)? É a que tem a pasta \"scripts\".", "Where is the port's folder (Matport VI)? It is the one with the \"scripts\" folder."), UseDescriptionForTitle = true };
        if (Directory.Exists(_settings.MatportRepositoryPath)) dialog.SelectedPath = _settings.MatportRepositoryPath;
        while (true)
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            if (File.Exists(Path.Combine(dialog.SelectedPath, "scripts", "play-foxhound.ps1"))) break;
            MessageBox.Show(this, T("Esta pasta não contém scripts\\play-foxhound.ps1. Escolha a pasta do port.", "This folder does not contain scripts\\play-foxhound.ps1. Pick the port's folder."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        using (var fill = new SolidBrush(Theme.Card)) g.FillPath(fill, path);
        using (var edge = new Pen(Theme.Line)) g.DrawPath(edge, path);
        using var head = Theme.Ui(9f, FontStyle.Bold | FontStyle.Italic);
        using var brush = new SolidBrush(Theme.Pink);
        g.DrawString(Heading, head, brush, 18, 12);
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
                : T($"{Gpu.Main}: DLSS e geração de quadros só rodam em NVIDIA; ficam desligados.", $"{Gpu.Main}: DLSS and frame generation run on NVIDIA only; they stay off.");
            pic.Controls.Add(note);
            if (!Gpu.DlssPossible) { _dlss.Enabled = _frameGen.Enabled = _fgType.Enabled = false; foreach (var t in _times) t.Enabled = false; }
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
            _times[i].Enabled = Gpu.DlssPossible && _frameGen.On && (!fsr || i == 0);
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
        box.BorderStyle = BorderStyle.FixedSingle;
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
