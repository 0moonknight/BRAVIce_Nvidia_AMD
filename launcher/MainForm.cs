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
        /// Shown whole at the right, the rest black (a name with "-direita" or "-right"), not cut to cover.
        public bool Right;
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

    /// <summary>Reads the folders again (the built-in sunset first), in the background.</summary>
    public void Reload()
    {
        var port = PortFolder;
        Task.Run(() =>
        {
            // The project's backgrounds (its launcher-assets release): those not here yet, at every
            // start. Fetched only while none were here, the images added to the release later never
            // came to a player who had the first ones.
            FetchDefaults();
            var files = Images(port);
            var loaded = new List<Slide>();
            foreach (var f in files)
            {
                var b = LoadScaled(f);
                if (b != null) loaded.Add(new Slide { Path = f, Source = b, Right = ShownRight(f) });
            }
            loaded.Add(new Slide { Source = Sunset(1920, 1080) });
            // All of them, the sunset too, in an order of chance each time.
            return loaded.OrderBy(_ => Random.Shared.Next()).ToList();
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
    /// <summary>A drawn icon (into the square given, in the ink) in place of <see cref="Icon"/>'s glyph.</summary>
    public Action<Graphics, RectangleF, Color>? DrawIcon { get; set; }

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
        if (DrawIcon != null)
        {
            var plain = StringFormat.GenericTypographic;
            float side = Font.GetHeight(g) * 1.15f, textW = g.MeasureString(Text, Font, PointF.Empty, plain).Width;
            float space = Font.Size * 0.8f, left = r.X + Math.Max(4, (r.Width - side - space - textW) / 2);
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
    private const string Version = "v3.7.1";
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
#if TESTER
        "BRAVICE_RENDER_RESOLUTION",
#endif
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
    /// <summary>The console's lines four times a second (the script writes thousands while preparing).</summary>
    private readonly System.Windows.Forms.Timer _consoleTimer = new() { Interval = 250 };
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
    private readonly PrepBar _prepBar = new();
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
    private readonly Caption[] _statusKey = [new(8.5f, FontStyle.Regular, Theme.Muted), new(8.5f, FontStyle.Regular, Theme.Muted), new(8.5f, FontStyle.Regular, Theme.Muted), new(8.5f, FontStyle.Regular, Theme.Muted)];
    private readonly Caption[] _statusValue = [new(10.5f, FontStyle.Bold), new(10.5f, FontStyle.Bold), new(10.5f, FontStyle.Bold), new(10.5f, FontStyle.Bold)];
    private readonly PillButton _updates = new() { Icon = "⟳", Size = new Size(200, 40), Radius = 10 };
    // Under it: the project on GitHub, with GitHub's mark.
    private readonly PillButton _github = new() { Size = new Size(200, 40), Radius = 10, DrawIcon = GitHubMark.Draw };
    /// <summary>An update of the port under way: how far, and what the version slot says meanwhile.</summary>
    private (float Done, string Text)? _update;
    // "Ajude o projeto": the project's Pix QR code and its copy-and-paste code.
    private readonly GlassCard _pixCard = new() { Radius = 18, Accent = true };
    private readonly PictureBox _pixQr = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Caption _pixTitle = new(13f, FontStyle.Bold | FontStyle.Italic, Theme.Text);
    private readonly Caption _pixNote = new(8.5f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _pixCopy = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Radius = 10, Icon = "⧉" };
    // The same card on the Help page.
    private readonly GlassCard _helpPix = new() { Radius = 18, Accent = true };
    private readonly PictureBox _helpPixQr = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Caption _helpPixTitle = new(13f, FontStyle.Bold | FontStyle.Italic, Theme.Text);
    private readonly Caption _helpPixNote = new(8.5f, FontStyle.Regular, Theme.Muted);
    private readonly PillButton _helpPixCopy = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Radius = 10, Icon = "⧉" };

    // Performance and graphics
    private readonly GlassCard _perfCard = new() { Accent = true };
    private readonly Caption _perfTitle = new(20f, FontStyle.Bold), _perfNote = new(9.5f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _perfList = new() { AutoScroll = true, BackColor = Theme.Ink };
    private readonly PillButton _perfSave = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(170, 44), Radius = 12 };
    private readonly PillButton _warm = new() { Icon = "⚡", Size = new Size(210, 44), Radius = 12 };
#if TESTER
    private readonly PillButton _threadLab = new() { Icon = "⚙", Size = new Size(174, 44), Radius = 12 };
#endif
    private readonly GlassCard _gfxCard = new() { Accent = true };
    private readonly Caption _gfxTitle = new(20f, FontStyle.Bold), _gfxNote = new(9.5f, FontStyle.Regular, Theme.Muted);
    private readonly Panel _gfxList = new() { AutoScroll = true, BackColor = Theme.Ink };
    private readonly PillButton[] _presets = [new(), new(), new(), new()];
    private readonly PillButton _gfxSave = new() { Fill = Theme.Pink, FillTo = Theme.Orange, Ink = Color.White, Size = new Size(170, 44), Radius = 12 };
    private readonly List<OptionRow> _perf = [];
    private readonly List<OptionRow> _gfx = [];
    private OptionRow? _console, _res, _tex, _dlss, _fg, _fgType, _fps, _mnk, _faces, _water, _preload;
#if TESTER
    private OptionRow? _renderRes;
#endif
    // Output resolution is independent of the Series S/X performance profile.
    private string _xRes = "2560x1440";

    private void MatchResToConsole()
    {
        if (_res == null) return;
        _res.Box.Enabled = true;
#if TESTER
        UpdateRenderResolutionChoices();
#endif
    }

#if TESTER
    /// <summary>Only offer internal sizes that fit the output and preserve its exact aspect ratio.</summary>
    private (string Text, string Value)[] RenderChoices(string output)
    {
        string[] sizes = output switch
        {
            "640x480" => ["320x240", "384x288", "512x384", "640x480"],
            "720x480" => ["480x320", "576x384", "720x480"],
            "720x576" => ["320x256", "400x320", "480x384", "600x480", "720x576"],
            _ => ["640x360", "768x432", "1024x576", "1280x720", "1536x864", "1792x1008", "2048x1152", "2560x1440", "3072x1728", "3840x2160"]
        };
        int[] outputSize = output.Split('x').Select(int.Parse).ToArray();
        var choices = new List<(string Text, string Value)> { (T("Padrão  ·  resolução do perfil/upscaler", "Default  ·  profile/upscaler resolution"), "") };
        foreach (var size in sizes)
        {
            int[] dimensions = size.Split('x').Select(int.Parse).ToArray();
            if (dimensions[0] > outputSize[0] || dimensions[1] > outputSize[1]) continue;
            choices.Add(($"{dimensions[0]} × {dimensions[1]}", size));
        }
        return choices.ToArray();
    }

    private void UpdateRenderResolutionChoices()
    {
        if (_renderRes == null || _res?.Value == null) return;
        string? previous = _renderRes.Value;
        var choices = RenderChoices(_res.Value);
        _renderRes.Choices = choices;
        _renderRes.Box.BeginUpdate();
        _renderRes.Box.Items.Clear();
        _renderRes.Box.Items.AddRange(choices.Select(c => c.Text).Cast<object>().ToArray());
        int selected = Array.FindIndex(choices, c => c.Value == previous);
        _renderRes.Box.SelectedIndex = selected >= 0 ? selected : 0;
        _renderRes.Box.EndUpdate();
        UpdateRenderResolutionAvailability();
    }

    private void UpdateRenderResolutionAvailability()
    {
        if (_renderRes == null) return;
        bool supported = Gpu.FsrInstead || _dlss?.Value != "off";
        _renderRes.Box.Enabled = supported;
        if (!supported) _renderRes.Select("");
    }
#endif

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
        UsePipelinesFolder();
        _stage.Resize += (_, _) => LayoutAll();
        _stage.SlideChanged += (_, _) => _stage.Invalidate(new Rectangle(_stage.Width - 400, _stage.Height - 60, 400, 60));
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
        _stage.Paused = _gameRunning || WindowState == FormWindowState.Minimized;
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
        _stage.Paused = _gameRunning || WindowState == FormWindowState.Minimized;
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
        bool show = ConsoleShown(PlayStage, _consoleError, _selected?.IsMatport == true, _cmd.Height);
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
        // The console: between the mod menu's switch and the steps.
        int consoleTop = 348 + 34, consoleBottom = Math.Max(392, ch - 74) - 10;
        _cmd.SetBounds(38, consoleTop, cw - 76, Math.Max(0, consoleBottom - consoleTop));
        _consoleClose.Location = new Point(_cmd.Right - _consoleClose.Width - 18, consoleTop + 2);
        int q = cw / 4;
        for (int i = 0; i < 4; i++)
        {
            _statusKey[i].SetBounds(i * q + 24, 20, q - 30, 18);
            _statusValue[i].SetBounds(i * q + 24, 44, q - 30, 24);
        }
        _prepBar.SetBounds(2 * q + 24, 72, q - 40, 6);
        _updates.Location = new Point(right - _updates.Width, top);
        _github.Location = new Point(right - _github.Width, _updates.Bottom + 8);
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
#if TESTER
        _threadLab.Location = new Point(_warm.Left - _threadLab.Width - 12, 26);
#endif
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
        _helpNote.SetBounds(32, 80, pw - 64, ph - 110 - 190);
        // The Pix card at the bottom left of the Help page.
        _helpPix.SetBounds(28, ph - 168 - 24, 340, 168);
        _helpPixQr.SetBounds(16, 18, 132, 132);
        _helpPixTitle.SetBounds(162, 20, 170, 28);
        _helpPixNote.SetBounds(164, 50, 168, 54);
        _helpPixCopy.SetBounds(160, 108, 166, 42);
        RefreshRail();
    }

    // ---- home ---------------------------------------------------------------------------------

    private void BuildHome()
    {
        _homeCard.Controls.AddRange([_kicker, _title, _subtitle, _seriesX, _seriesS, _summary, _play, _settingsBtn, _modMenu]);
        _homeCard.Controls.AddRange(_steps);
        _homeCard.Controls.Add(_cmd);
        _homeCard.Controls.Add(_consoleClose);
        _consoleClose.BringToFront();
        _consoleClose.Click += (_, _) => { _consoleError = false; UpdateConsole(); };
        foreach (var s in _steps) { s.Font = Theme.Ui(9f, FontStyle.Bold); s.Cursor = Cursors.Default; }
        _seriesX.Click += (_, _) => SetConsole("series-x");
        _seriesS.Click += (_, _) => SetConsole("series-s");
        _play.Font = Theme.Ui(14f, FontStyle.Bold | FontStyle.Italic);
        _play.Click += (_, _) => LaunchSelected();
        _settingsBtn.Click += (_, _) => ShowPage(1);
        _modMenu.Changed += (_, _) => { if (_selected != null) { _selected.ModMenu = _modMenu.On; Save(); RefreshHome(); } };
        _statusCard.Controls.AddRange(_statusKey);
        _statusCard.Controls.AddRange(_statusValue);
        _statusCard.Controls.Add(_prepBar);
        _updates.Click += async (_, _) => await UpdatePort();
        _github.Click += (_, _) => OpenUrl(ProjectUrl);
        Add(0, _homeCard);
        Add(0, _statusCard);
        Add(0, _updates);
        Add(0, _github);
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
            string up = Gpu.DlssPossible ? "DLSS" : "FSR";
            string dlss = game.DlssMode == "off" ? T($"{up} desligado", $"{up} off") : $"{up} {game.DlssMode}";
            string fg = game.FrameGeneration ? T($"geração de quadros {(Gpu.DlssPossible ? game.FrameGenerationMultiplier : 2)}x", $"frame generation {game.FrameGenerationMultiplier}x") : T("sem geração de quadros", "no frame generation");
            _summary.Text = _gameRunning
                ? T("O jogo está aberto. O lançador descansa para não pesar.", "The game is running. The launcher rests so it does not weigh on it.")
                : _prepStep != null
                    ? T("Preparando os shaders antes de abrir o jogo (a barra embaixo mostra a etapa). O jogo abre sozinho no fim. Clique em PREPARANDO para interromper: o que já foi feito fica guardado.",
                        "Preparing shaders before the game opens (the bar below shows the step). The game opens by itself at the end. Click PREPARING to interrupt: what was done is kept.")
                    : PlayStage == "preparing"
                        ? T("Preparando: conferindo o runtime e os arquivos da NVIDIA…", "Preparing: checking the runtime and NVIDIA's files…")
                        : PlayStage == "executing"
                            ? T("Executando: o jogo está abrindo. A janela dele aparece em instantes.", "Starting: the game is opening. Its window shows in a moment.")
                            : T($"{dlss}  ·  {fg}. Um clique em JOGAR: os shaders são preparados enquanto o jogo abre.", $"{dlss}  ·  {fg}. One click on PLAY: shaders are prepared while the game opens.");
            SetStep(0, T("Runtime", "Runtime"), runtime);
            SetStep(1, "Shaders", shaders);
            SetStep(2, T("Jogar", "Play"), _gameRunning);
        }
        else _summary.Text = game == null ? T("Clique em ⚙ e escolha a pasta do port e o game_scarlett_master.exe.", "Click ⚙ and pick the port folder and game_scarlett_master.exe.") : "";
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
        // An update of the port (Tools/Home → Check for updates) borrows the bar, under the version.
        int quarter = _statusCard.Width / 4;
        if (_update is { } u)
        {
            _statusValue[3].Text = u.Text;
            _prepBar.SetBounds(3 * quarter + 24, 72, quarter - 40, 6);
            _prepBar.Done = u.Done;
            _prepBar.Visible = true;
        }
        else _prepBar.SetBounds(2 * quarter + 24, 72, quarter - 40, 6);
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
        // The choices carry what each one costs (measured): the open list is as wide as its longest line.
        box.DropDownWidth = Math.Max(box.Width, choices.Select(c => TextRenderer.MeasureText(c.Item1, box.Font).Width).DefaultIfEmpty(0).Max() + 28);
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
#if TESTER
        _perfCard.Controls.AddRange([_perfTitle, _perfNote, _perfSave, _warm, _threadLab, _perfList]);
        _threadLab.Click += (_, _) =>
        {
            var path = PortSettingsFile;
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show(this, T("Selecione primeiro a pasta do port.", "Select the port folder first."), "BRA VIce TEST", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using var dialog = new ThreadSettingsDialog(path);
            dialog.ShowDialog(this);
        };
        _threadLab.BringToFront();
#else
        _perfCard.Controls.AddRange([_perfTitle, _perfNote, _perfSave, _warm, _perfList]);
#endif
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
            (T("Xbox Series S  (recomendado: 13–16 fps reais na cidade em RTX 5060 + Ryzen 5 3600)", "Xbox Series S  (recommended: 13–16 real fps in the city on an RTX 5060 + Ryzen 5 3600)"), "series-s"),
            (T("Xbox Series X  (mais pesado: pede mais de 10 GB de VRAM)", "Xbox Series X  (heavier: needs over 10 GB of VRAM)"), "series-x"));
        _res = Row(_perfList, _perf, T("Resolução de saída", "Output resolution"), ref y, [],
            ("SD  ·  640 × 480", "640x480"), ("SD widescreen  ·  720 × 480", "720x480"),
            ("SD PAL  ·  720 × 576", "720x576"), ("HD  ·  1280 × 720", "1280x720"),
            ("HD+  ·  1600 × 900", "1600x900"), ("Full HD  ·  1920 × 1080", "1920x1080"),
            ("QHD  ·  2560 × 1440", "2560x1440"), ("4K UHD  ·  3840 × 2160", "3840x2160"));
        _console.Box.SelectedIndexChanged += (_, _) => MatchResToConsole();
        _res.Box.SelectedIndexChanged += (_, _) => MatchResToConsole();
#if TESTER
        _renderRes = Row(_perfList, _perf, T("Resolução interna personalizada", "Custom internal resolution"), ref y, [],
            (T("Padrão  ·  resolução do perfil/upscaler", "Default  ·  profile/upscaler resolution"), ""));
        UpdateRenderResolutionChoices();
#endif
        _dlss = Row(_perfList, _perf, Gpu.FsrInstead ? "AMD FSR 4 / 3.1" : "DLSS", ref y, [],
            (T("DLAA  (melhor imagem)", "DLAA  (best picture)"), "dlaa"), (T("Qualidade", "Quality"), "quality"), (T("Equilibrado", "Balanced"), "balanced"),
            (T("Desempenho  (recomendado; menos VRAM, o FPS quase não muda)", "Performance  (recommended; less VRAM, FPS barely changes)"), "performance"), (T("Desligado  (upscaler do jogo)", "Off  (game's upscaler)"), "off"));
#if TESTER
        _dlss.Box.SelectedIndexChanged += (_, _) => UpdateRenderResolutionAvailability();
#endif
        _fg = Row(_perfList, _perf, T("Geração de quadros", "Frame generation"), ref y, [],
            (T("Desligada  (menos VRAM e menos atraso)", "Off  (less VRAM and less lag)"), "0"),
            (T("2x  (recomendado: dobra os quadros na tela, usa ~1,5 GB de VRAM)", "2x  (recommended: doubles frames on screen, takes ~1.5 GB of VRAM)"), "2"),
            (T("3x  (RTX 50; mais atraso e artefatos com menos de 20 fps reais)", "3x  (RTX 50; more lag and artefacts under 20 real fps)"), "3"),
            (T("4x  (RTX 50; idem, só com folga de VRAM)", "4x  (RTX 50; likewise, only with spare VRAM)"), "4"));
        _fgType = Row(_perfList, _perf, T("Tipo de geração", "Frame generation type"), ref y, [],
            (T("Automático", "Automatic"), "auto"), ("NVIDIA DLSS", "dlss"), (T("AMD FSR 3  (só 2x)", "AMD FSR 3  (2x only)"), "fsr"));
        _fps = Row(_perfList, _perf, T("Limite de FPS", "FPS cap"), ref y, [],
            (T("Sem limite  (recomendado)", "No cap  (recommended)"), "1000"), ("60", "60"), (T("30  (o do jogo)", "30  (the game's own)"), "30"));
        Section(_perfList, T("TEXTURAS E MEMÓRIA", "TEXTURES AND MEMORY"), ref y);
        _tex = Row(_perfList, _perf, T("Texturas", "Textures"), ref y, [],
            (T("Alta  (placas de 10 GB ou mais; em 8 GB estoura a VRAM e o jogo fecha)", "High  (10 GB cards or more; on 8 GB it fills VRAM and the game closes)"), "high"),
            (T("Média  (recomendado em 8 GB; uma textura ou outra chega um pouco depois)", "Medium  (recommended on 8 GB; the odd texture comes a little later)"), "medium"),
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
        _perfList.Controls.Add(new Label { Left = 16, Top = y + 10, Width = 860, Height = 84, ForeColor = Theme.Muted, BackColor = Theme.Ink, Font = Theme.Ui(9f),
            Text = Gpu.DlssPossible
                ? T("Valem na próxima vez que você clicar em JOGAR (que também salva; o que você mudar no F1 também vale). O limite deste port é o processador: a placa fica ~35 % ocupada, então baixar a resolução quase não sobe o FPS. A geração de quadros usa o DLSS: com ele Desligado, o jogo o liga em modo nativo (DLAA; Qualidade no Series S), na mesma resolução.", "They apply the next time you click PLAY (which also saves; what you change in F1 counts too). This port is limited by the processor: the card sits ~35 % busy, so a lower resolution barely raises FPS. Frame generation runs on DLSS: with it Off, the game turns it on at native size (DLAA; Quality on Series S), at the same resolution.")
                : T($"{Gpu.Main}: o upscale é o AMD FSR 4 (ou 3.1, conforme a placa) na qualidade escolhida, e a geração de quadros é o FSR 3, só 2x. Ela usa o FSR: com ele Desligado, o jogo o liga em modo nativo, na mesma resolução.", $"{Gpu.Main}: upscaling is AMD FSR 4 (or 3.1, by card) at the quality chosen, and frame generation is FSR 3, 2x only. It runs on FSR: with it Off, the game turns it on at native size, at the same resolution.") });
        if (!Gpu.DlssPossible) { _fgType.Box.Enabled = false; }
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
        var defaultResolution = game?.ConsoleProfile == "series-x" ? "2560x1440" : "1920x1080";
        _xRes = Get("BRAVICE_MENU_RES", defaultResolution);
        var savedResolution = Get("BRAVICE_MENU_RES", defaultResolution) switch
        {
            "1440" or "1080to1440" when game?.ConsoleProfile != "series-x" => "1920x1080",
            "1440" or "1080to1440" => "2560x1440",
            "4k" when game?.ConsoleProfile != "series-x" => "1920x1080",
            "4k" => "3840x2160",
            "series-s-1080" => "1920x1080",
            var value => value
        };
        // Settings from earlier builds may contain 5K/6K/8K; fall back to the profile default.
        if (!_res!.Choices.Any(choice => choice.Value == savedResolution)) savedResolution = defaultResolution;
        _res.Select(savedResolution);
        MatchResToConsole();
        _dlss!.Select(game?.DlssMode ?? "performance");
#if TESTER
        UpdateRenderResolutionChoices();
        string savedRender = Get("BRAVICE_RENDER_RESOLUTION", "");
        _renderRes!.Select(_renderRes.Choices.Any(c => c.Value == savedRender) ? savedRender : "");
        UpdateRenderResolutionAvailability();
#endif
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
            foreach (var r in _gfx) r.Box.Enabled = false;
            // No file yet: the game makes it with its own values, so only the textures' default is left to set.
            ApplyFpsDefaultsOnce();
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
                if (r.Box.Enabled && oldDefault.TryGetValue(r.Keys[0], out var d) && r.Value == d.Old) r.Select(d.New);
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
        foreach (var r in _gfx)
            if (r.Box.Enabled && sets[n].TryGetValue(r.Keys[0], out var v)) r.Select(v);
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
                lines.Add("BRAVICE_MENU_RES=" + (_res!.Value ?? _xRes));
#if TESTER
                if (_renderRes?.Box.Enabled == true && !string.IsNullOrEmpty(_renderRes.Value))
                    lines.Add("BRAVICE_RENDER_RESOLUTION=" + _renderRes.Value);
#endif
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
        psi.ArgumentList.Add("-Dlss"); psi.ArgumentList.Add(game.DlssMode);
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
        Tool("🗄", ChoosePipelinesFolder);
        Tool("🖼", () =>
        {
            var dir = Path.Combine(local, "MatportVI", "backgrounds");
            Directory.CreateDirectory(dir);
            OpenFolder(dir);
        });
        Tool("⬇", () => RunDependencyScript("Get-NVIDIA-DLSS.cmd"));
        Tool("⬇", () => RunDependencyScript("Get-AMD-FSR.cmd"));
        Tool("🗎", () => OpenFolder(Path.Combine(local, "bravice", "logs")));
        Tool("💾", () => OpenFolder(Path.Combine(local, "bravice", "data", "7952987A", "saves")));
        Tool("↺", () => _stage.Reload());
        Tool("⟲", () => Setup(true));
        Add(4, _toolsCard);
    }

    private void BuildHelp()
    {
        _helpCard.Controls.AddRange([_helpTitle, _helpNote, _helpPix]);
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
        _github.Text = T("Projeto no GitHub", "Project on GitHub");
        _helpPixTitle.Text = _pixTitle.Text;
        _helpPixNote.Text = _pixNote.Text;
        _helpPixCopy.Text = _pixCopy.Text;
        string[] keys = [T("Placa de vídeo", "Graphics card"), "Runtime", "Shaders", T("Versão", "Version")];
        for (int i = 0; i < 4; i++) _statusKey[i].Text = keys[i];
        _perfTitle.Text = T("Desempenho", "Performance");
        _perfNote.Text = T("Opções do port: imagem, texturas, correções e controles. JOGAR salva antes de abrir.", "Port options: picture, textures, fixes and controls. PLAY saves before opening.");
        _perfSave.Text = T("SALVAR", "SAVE");
        _warm.Text = T("COMPILAR SHADERS", "COMPILE SHADERS");
#if TESTER
        _threadLab.Text = T("THREAD LAB", "THREAD LAB");
#endif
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
            T("Pasta do port", "Port folder"), T("Executável do jogo", "Game executable"), T("Pasta dos pipelines", "Pipelines folder"), T("Imagens de fundo", "Background images"),
            T("Baixar NVIDIA DLSS", "Get NVIDIA DLSS"), T("Baixar AMD FSR", "Get AMD FSR"), T("Abrir logs", "Open logs"),
            T("Abrir saves", "Open saves"), T("Recarregar imagens", "Reload images"), T("Configurar de novo", "Set up again"),
        ];
        for (int i = 0; i < _toolButtons.Count; i++) _toolButtons[i].Text = tools[i];
        _toolsNote.Text = T(
            $"Placa detectada: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}). Pasta do port: {FindRepositoryRoot() ?? "—"}\nPasta dos pipelines: {PipelinesFolder}\n\n" +
            "Pasta dos pipelines: onde ficam os shaders e pipelines já preparados. Ao trocar de port, aponte para a mesma pasta: só o que faltar será preparado.\n\n" +
            "Imagens de fundo: ponha JPG ou PNG em \"Imagens de fundo\" (ou numa pasta backgrounds ao lado do lançador) e clique em Recarregar. Sem imagens, aparece o pôr do sol do próprio lançador.\n\n" +
            "NVIDIA: DLSS e geração de quadros (RTX 20 em diante; 3x/4x só RTX 50). AMD/Intel: o jogo usa o upscaler dele. Com 16 GB de RAM use Series S.",
            $"Detected card: {Gpu.Main} ({Gpu.Vendor.ToUpperInvariant()}). Port folder: {FindRepositoryRoot() ?? "—"}\nPipelines folder: {PipelinesFolder}\n\n" +
            "Pipelines folder: where the shaders and pipelines already prepared are kept. When you change ports, point it at the same folder: only what is missing is prepared.\n\n" +
            "Background images: put JPG or PNG files in \"Background images\" (or a backgrounds folder next to the launcher) and click Reload. Without images, the launcher's own sunset shows.\n\n" +
            "NVIDIA: DLSS and frame generation (RTX 20 and later; 3x/4x on RTX 50 only). AMD/Intel: the game uses its own upscaler. With 16 GB of RAM use Series S.");
        _helpTitle.Text = T("Ajuda", "Help");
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
