using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MatportLauncher;

/// <summary>
/// Hardware-accelerated WebView2 host for the BRA VIce modern UI.
/// Keeps 100% of the native C# BRA VIce backend (launching, play-foxhound.ps1 streaming,
/// bravice-settings.txt, settings.xml, SHA-256 updater, GPU/VRAM/pagefile checks, dialogs)
/// while delegating rendering to Chromium's GPU compositor (DirectComposition + WebGL2 + CSS backdrop-filter).
/// </summary>
public sealed class WebLauncherForm : Form
{
    private const string Version = "v5.0.0";
    private const string ProjectUrl = "https://github.com/0moonknight/BRAVIce_Nvidia_AMD";
    private const string LatestReleaseApi = "https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/latest";
    // Cole aqui a URL do seu Cloudflare Worker (ex: "https://bravice-log-relay.seu-subdominio.workers.dev")
    // Ou crie um arquivo relay-url.txt ao lado do .exe. Se ficar vazio, usa fallback automático no navegador.
    private const string LogRelayUrl = "https://bravice-log-relay.lucasleles30.workers.dev";
    private const string HeatHazeOnly = "731a39171b568298";
    private const string SeriesSRes = "series-s-1080";
    private static readonly string[] KeptOnUpdate = ["bravice-settings.txt", "game-path.txt", "launch-last.txt", "bravice.toml"];
    private static readonly string[] Owned =
    [
        "BRAVICE_MENU_RES", "BRAVICE_MENU_FPS", "BRAVICE_TEXTURE_ROOM_PERCENT", "BRAVICE_LEVELS_ON_DEMAND",
        "BRAVICE_MNK", "BRAVICE_LEAVE_OUT", "BRAVICE_WATER_LIGHT",
        "BRAVICE_MENU_CONSOLE", "BRAVICE_MENU_DLSS", "BRAVICE_MENU_FRAMEGEN", "BRAVICE_MENU_FG_TYPE",
    ];

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex ShadersLine = new(@"^(\d+) shaders in the cache(, (\d+) do not translate)?", RegexOptions.Compiled);
    private static readonly Regex ToMakeLine = new(@"pipelines known, .*?(\d+) to make", RegexOptions.Compiled);
    private static readonly Regex PipelineProgressLine = new(@"^(\d+) of (\d+)(?:\s*,|\s*$)", RegexOptions.Compiled);
    private static readonly Regex MadeLine = new(@"^(\d+) made in ", RegexOptions.Compiled);
    private static readonly Regex LibraryStart = new(@"^into the pipeline library: (\d+) pipelines", RegexOptions.Compiled);
    private static readonly Regex LibraryLine = new(@"^(\d+) of (\d+) in the library", RegexOptions.Compiled);
    private static readonly Regex PreloadEnd = new(@"^Preload (done|ended with code (-?\d+)) after", RegexOptions.Compiled);

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(255, 11, 12, 16) };
    private readonly LauncherSettings _settings = SettingsStore.Load();
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 1800 };
    private readonly System.Windows.Forms.Timer _consoleTimer = new() { Interval = 250 };
    private readonly ConcurrentQueue<string> _consoleNew = new();
    private readonly List<string> _consoleBuffer = [];
    private readonly object _scriptLock = new();
    private readonly Queue<string> _scriptTail = new();

    private GameEntry? _selected;
    private bool _webReady;
    private bool _gameRunning;
    private bool _consoleError;
    private string _shownStage = "idle";
    private string _xRes = "1440";
    /// <summary>Run the diagnostics build (target\diag) instead of release: only for this session, release whenever the launcher opens.</summary>
    private bool _diagBuild;
    private (long Made, long Total)? _prep;
    private string? _prepStep;
    private (float Done, string Text)? _update;
    private string? _pixQrDataUrl;
    private string _uiRoot = AppContext.BaseDirectory;

    private Process? _script;
    private StreamWriter? _scriptLog;
    private string? _scriptLogPath, _gameLogPath;
    private (string Step, long Made, long Total)? _live;
    private int? _prepFailed;
    private string? _failure;
    private bool _sawGame, _minimizeOnGame, _cancelled, _starting, _promptedLogForSession;
    private long _lastPush;
    private DateTime _startedUtc;
    private bool _applyingDefaults;

    private bool English => _settings.Language == "en";
    private string T(string pt, string en) => English ? en : pt;
    private string? RuntimePath => FindRepositoryRoot() is { } root ? Compat.RuntimeIn(root) : null;
    private static string DefaultPipelinesFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "cache");
    private string PipelinesFolder => !string.IsNullOrWhiteSpace(_settings.PipelinesPath) ? _settings.PipelinesPath : DefaultPipelinesFolder;
    private string PreloadMarker => Path.Combine(PipelinesFolder, "matport-preload-ok.txt");
    private static string PrepFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "prep-progress.txt");
    private string? PortSettingsFile => FindRepositoryRoot() is { } root ? Compat.SettingsIn(root) : null;
    private bool ScriptRunning => _script is { } s && !s.HasExited;

    public WebView2 WebView => _web;

    public WebLauncherForm()
    {
        Text = "BRA VIce";
        MinimumSize = new Size(1180, 740);
        Size = new Size(1360, 840);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(11, 12, 16);
        ForeColor = Color.FromArgb(245, 247, 252);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        _selected = _settings.Games.Where(g => g.IsMatport).OrderByDescending(g => g.LastPlayedUtc).FirstOrDefault()
                    ?? _settings.Games.OrderByDescending(g => g.LastPlayedUtc).FirstOrDefault();

        UsePipelinesFolder();
        _pixQrDataUrl = BuildPixQrDataUrl();

        Controls.Add(_web);
        _watch.Tick += (_, _) => WatchGame();
        _watch.Start();
        _consoleTimer.Tick += (_, _) => FlushConsole();
        _consoleTimer.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await InitWebViewAsync();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PushPausedState();
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            var baseCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "webview2-cache");
            CoreWebView2Environment env;
            try
            {
                env = await CoreWebView2Environment.CreateAsync(null, baseCache);
                await _web.EnsureCoreWebView2Async(env);
            }
            catch (COMException cex) when ((uint)cex.ErrorCode == 0x800700AAu)
            {
                // Another instance (or restarting dev-watch) holds the default cache lock — use isolated per-process cache!
                var altCache = Path.Combine(Path.GetTempPath(), $"bravice-wv2-{Environment.ProcessId}");
                env = await CoreWebView2Environment.CreateAsync(null, altCache);
                await _web.EnsureCoreWebView2Async(env);
            }

            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreDevToolsEnabled = false;

            _uiRoot = ResolveUiRoot();
            core.SetVirtualHostNameToFolderMapping(
                "bravice.local",
                _uiRoot,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += OnWebMessage;
            core.Navigate("https://bravice.local/ui/index.html");
        }
        catch (Exception ex)
        {
            Debug.WriteLine("WebView2 Init Error: " + ex);
            MessageBox.Show(this, $"Erro ao inicializar WebView2:\n{ex.Message}", "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string cmd = root.GetProperty("cmd").GetString() ?? "";
            switch (cmd)
            {
                case "ready":
                    _webReady = true;
                    ApplyFpsDefaultsOnce();
                    PushState();
                    PushPausedState();
                    BeginInvoke(() => Setup(false));
                    break;
                case "setLang":
                    SetLanguage(root.GetProperty("lang").GetString() ?? "pt-BR");
                    break;
                case "selectGame":
                    SelectGameById(root.GetProperty("id").GetString() ?? "");
                    break;
                case "setConsole":
                    if (_selected != null)
                    {
                        _selected.ConsoleProfile = root.GetProperty("profile").GetString() == "series-x" ? "series-x" : "series-s";
                        Save();
                        PushState();
                    }
                    break;
                case "setModMenu":
                    if (_selected != null)
                    {
                        _selected.ModMenu = root.GetProperty("on").GetBoolean();
                        Save();
                        PushState();
                    }
                    break;
                case "setBuild":
                    _diagBuild = root.TryGetProperty("build", out var bEl) && bEl.GetString() == "diag";
                    PushState();
                    break;
                case "play":
                    LaunchSelected();
                    break;
                case "closeConsole":
                    _consoleError = false;
                    PushState();
                    break;
                case "updatePort":
                    // BRAVIce on larp: built from this folder; the BRAVIce releases are another runtime.
                    SendModal("alert", T("Atualização", "Update"), T("Esta versão (base larp) é compilada nesta pasta: use cargo build --release -p larp. A atualização automática baixaria o runtime do BRAVIce, que é outro.", "This build (larp base) is compiled in this folder: use cargo build --release -p larp. The automatic update would download the BRAVIce runtime, which is a different one."));
                    break;
                case "openUrl":
                    if (root.TryGetProperty("url", out var u) && u.GetString() is { Length: > 0 } url) OpenUrl(url);
                    break;
                case "copyPix":
                    try { Clipboard.SetText(Pix.Payload); } catch { }
                    break;
                case "saveOptions":
                    SaveOptionsFromWeb(root);
                    break;
                case "warmShaders":
                    Warm();
                    break;
                case "addGame":
                    AddGame();
                    break;
                case "editGame":
                    EditSelected();
                    break;
                case "removeGame":
                    RemoveSelected();
                    break;
                case "confirmRemoveGame":
                    ConfirmRemoveSelected();
                    break;
                case "pickPortFolder":
                    if (ChooseMatportRepository(quiet: true)) PushState();
                    break;
                case "pickGameExe":
                    PickGameExecutable();
                    break;
                case "toggleFavorite":
                    ToggleFavorite();
                    break;
                case "tool":
                    HandleTool(root.GetProperty("id").GetString() ?? "");
                    break;
                case "sendLog":
                    var desc = root.TryGetProperty("description", out var dEl) ? (dEl.GetString() ?? "") : "";
                    var crashed = root.TryGetProperty("crashed", out var cEl) && cEl.GetBoolean();
                    var forceBrowser = root.TryGetProperty("forceBrowser", out var fbEl) && fbEl.GetBoolean();
                    _ = SendDiagnosticLogAsync(desc, crashed, forceBrowser);
                    break;
                case "openSendLog":
                    PromptSendLog(crashed: _failure != null);
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("WebMessage error: " + ex);
        }
    }

    private void SendJson(object payload)
    {
        if (!_webReady || IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => SendJson(payload)); } catch { }
            return;
        }
        if (_web.CoreWebView2 == null) return;
        try
        {
            _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload, JsonOpts));
        }
        catch (Exception ex)
        {
            Debug.WriteLine("SendJson error: " + ex);
        }
    }

    private void PushPausedState()
    {
        bool paused = _gameRunning || WindowState == FormWindowState.Minimized;
        SendJson(new { type = "pause", paused });
    }

    private void PushState()
    {
        if (!_webReady) return;
        AdoptMenuChoices();
        var root = FindRepositoryRoot();
        bool hasRoot = root != null;
        bool hasRuntime = RuntimePath is { } rp && File.Exists(rp);
        bool hasShaders = hasRuntime && ShadersPreparedFor(RuntimePath!);

        var cardShort = Gpu.Main.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon(TM) ", "Radeon ").Replace("AMD Radeon ", "Radeon ");
        if (cardShort.Length > 20) cardShort = cardShort[..20] + "…";

        var perf = ReadCurrentPerfOptions();
        var gfx = ReadCurrentGfxOptions();
        var slides = GetSlideUrls();

        object? prepObj = null;
        if (_prep is { } p)
        {
            float done = p.Total > 0 ? (float)p.Made / p.Total : 0f;
            float bar = _prepStep == "shaders" && p.Total == 0 ? 0.33f : done;
            string label = _prepStep switch
            {
                "shaders" => p.Total > 0 ? T("1/3 TRADUZIDOS", "1/3 TRANSLATED") : T($"1/3 SHADERS {p.Made:N0}", $"1/3 SHADERS {p.Made:N0}"),
                "pipelines" => T($"2/3 PIPELINES {p.Made}/{p.Total}", $"2/3 PIPELINES {p.Made}/{p.Total}"),
                "library" => T($"3/3 BIBLIOTECA {done:P0}", $"3/3 LIBRARY {done:P0}"),
                _ => p.Total > 0 ? T($"PREPARANDO {done:P0}", $"PREPARING {done:P0}") : T("PREPARANDO…", "PREPARING…"),
            };
            prepObj = new { step = _prepStep, made = p.Made, total = p.Total, progress = Math.Clamp(bar, 0f, 1f), label };
        }

        object? updateObj = _update is { } upd ? new { done = Math.Clamp(upd.Done, 0f, 1f), text = upd.Text } : null;

        bool showConsole = _selected?.IsMatport == true && (_consoleError || PlayStage is "preparing" or "executing");

        var gamesDto = _settings.Games
            .OrderByDescending(g => g.IsMatport)
            .ThenByDescending(g => g.Favorite)
            .ThenByDescending(g => g.LastPlayedUtc)
            .Select(g => new
            {
                id = g.Id,
                name = g.Name,
                isMatport = g.IsMatport,
                favorite = g.Favorite,
                launchCount = g.LaunchCount,
                lastPlayed = g.LastPlayedUtc.HasValue ? g.LastPlayedUtc.Value.ToLocalTime().ToString("dd/MM") : "",
                consoleProfile = g.ConsoleProfile,
                dlssMode = g.DlssMode,
                frameGeneration = g.FrameGeneration,
                frameGenerationMultiplier = g.FrameGenerationMultiplier,
                frameGenerationType = g.FrameGenerationType,
                modMenu = g.ModMenu,
                initials = g.IsMatport ? "VI" : Theme.Initials(g.Name),
                coverUrl = BuildCoverDataUrl(g),
            })
            .ToList();

        SendJson(new
        {
            type = "state",
            lang = _settings.Language,
            version = _gameRunning ? T("JOGANDO", "PLAYING") : InstalledVersion(),
            installedVersion = InstalledVersion(),
            projectUrl = ProjectUrl,
            gpu = new
            {
                name = Gpu.Main,
                shortName = cardShort,
                vendor = Gpu.Vendor,
                dlssPossible = Gpu.DlssPossible,
                smallCard = Gpu.SmallCard,
                vramGb = Math.Round(Gpu.VramGb, 1),
            },
            portRoot = root ?? "—",
            portRootValid = hasRoot,
            gameExePath = _settings.Games.FirstOrDefault(g => g.IsMatport)?.ExecutablePath ?? "",
            gameExeValid = _settings.Games.FirstOrDefault(g => g.IsMatport) is { } mp && File.Exists(mp.ExecutablePath),
            pipelinesFolder = PipelinesFolder,
            hasRoot,
            hasRuntime,
            hasShaders,
            gameRunning = _gameRunning,
            playStage = PlayStage,
            prep = prepObj,
            update = updateObj,
            consoleVisible = showConsole,
            consoleError = _consoleError,
            consoleText = string.Join("\n", _consoleBuffer),
            pixQr = _pixQrDataUrl,
            slides,
            selectedId = _selected?.Id ?? "",
            games = gamesDto,
            perf,
            gfx,
        });
    }

    private static string ResolveUiRoot()
    {
        // Local dev / side-by-side folder takes precedence when present
        var localIndex = Path.Combine(AppContext.BaseDirectory, "ui", "index.html");
        if (File.Exists(localIndex)) return AppContext.BaseDirectory;

        // Standalone single-file .exe: extract embedded ui/ & assets/ once into %LOCALAPPDATA%\bravice\ui-bundle\<stamp>
        var exeInfo = new FileInfo(Environment.ProcessPath ?? Application.ExecutablePath);
        var stamp = $"{Version}-{exeInfo.Length}-{exeInfo.LastWriteTimeUtc.Ticks}";
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "ui-bundle", stamp);
        var marker = Path.Combine(root, ".ready");
        if (File.Exists(marker) && File.Exists(Path.Combine(root, "ui", "index.html")))
            return root;

        Directory.CreateDirectory(root);
        var asm = typeof(WebLauncherForm).Assembly;
        foreach (var resName in asm.GetManifestResourceNames())
        {
            const string prefix = "bundle/";
            if (!resName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rel = resName[prefix.Length..].Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var dest = Path.Combine(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null) continue;
            using var fs = File.Create(dest);
            stream.CopyTo(fs);
        }
        try { File.WriteAllText(marker, stamp); } catch { }
        return root;
    }

    private List<string> GetSlideUrls()
    {
        var list = new List<string>();
        try
        {
            var dir = Path.Combine(_uiRoot, "assets", "morph");
            if (Directory.Exists(dir))
            {
                foreach (var f in Directory.EnumerateFiles(dir)
                    .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add("/assets/morph/" + Uri.EscapeDataString(Path.GetFileName(f)));
                }
            }
        }
        catch { }
        return list;
    }

    private static string? BuildPixQrDataUrl()
    {
        try
        {
            using var img = Pix.Qr();
            if (img == null) return null;
            using var ms = new MemoryStream();
            img.Save(ms, ImageFormat.Png);
            return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch { return null; }
    }

    private static readonly Dictionary<string, string?> CoverCache = new(StringComparer.OrdinalIgnoreCase);

    private static string? BuildCoverDataUrl(GameEntry g)
    {
        if (string.IsNullOrWhiteSpace(g.CoverPath) || !File.Exists(g.CoverPath)) return null;
        if (CoverCache.TryGetValue(g.CoverPath, out var cached)) return cached;
        try
        {
            using var raw = Image.FromFile(g.CoverPath);
            float scale = Math.Min(1f, Math.Min(360f / raw.Width, 500f / raw.Height));
            using var bmp = new Bitmap(Math.Max(1, (int)(raw.Width * scale)), Math.Max(1, (int)(raw.Height * scale)));
            using (var gr = Graphics.FromImage(bmp))
            {
                gr.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                gr.DrawImage(raw, 0, 0, bmp.Width, bmp.Height);
            }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Jpeg);
            var url = "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
            CoverCache[g.CoverPath] = url;
            return url;
        }
        catch { return null; }
    }

    // ---- Options read/write (100% identical to original BRA VIce launcher) ---------------------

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

    private object ReadCurrentPerfOptions()
    {
        var game = _selected?.IsMatport == true ? _selected : _settings.Games.FirstOrDefault(g => g.IsMatport);
        var saved = ReadPortSettings();
        string Get(string k, string d) => saved.TryGetValue(k, out var v) ? v : d;
        string console = game?.ConsoleProfile == "series-x" ? "series-x" : "series-s";
        _xRes = Get("BRAVICE_MENU_RES", "1440");
        string res = console == "series-s" ? SeriesSRes : _xRes;
        string dlss = game?.DlssMode ?? "performance";
        string fg = game?.FrameGeneration == true ? (Gpu.DlssPossible ? Math.Clamp(game.FrameGenerationMultiplier, 2, 4).ToString() : "2") : "0";
        string fgType = game?.FrameGenerationType ?? "auto";
        string fpsRaw = Get("BRAVICE_MENU_FPS", "1000");
        string fps = fpsRaw is "60" or "30" ? fpsRaw : "1000";
        string tex = Get("BRAVICE_LEVELS_ON_DEMAND", "") == "1" ? "low" : Get("BRAVICE_TEXTURE_ROOM_PERCENT", "") == "75" ? "medium" : "high";
        string faces = Get("BRAVICE_LEAVE_OUT", "") == HeatHazeOnly ? "on" : "off";
        string water = Get("BRAVICE_WATER_LIGHT", "") == "0" ? "off" : "on";
        string mnk = Get("BRAVICE_MNK", "") == "1" ? "on" : "off";
        string preload = _settings.PreloadMode is "always" or "never" ? _settings.PreloadMode : "auto";
        string build = _diagBuild ? "diag" : "release";
        return new { console, res, xRes = _xRes, dlss, fg, fgType, fps, tex, faces, water, mnk, preload, build };
    }

    private static string? GameSettingsFile()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "data");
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

    private static readonly string[][] GfxKeyGroups =
    [
        ["lodScale"], ["smallCullThreshold"], ["grassLod"], ["treeTessellationEnabled"],
        ["damageModelsEnabled"], ["decorationResolutionShift"], ["shadowParticleShadows"],
        ["shadowLongShadows"], ["shadowAlphaTintedShadows"], ["ssroSampleCount"],
        ["volumetricsRaymarchResolutionUnclamped"], ["lensFlaresScreenResDivExponent"], ["motionBlur"],
        ["anisotropicFiltering"], ["sharpenEnabled"], ["sharpenIntensity"], ["manualMipBias"],
        ["waterReflectionResX", "waterReflectionResY"], ["waterReflectionSSR"], ["maxTexUpgradesPerFrame"],
    ];

    private object ReadCurrentGfxOptions()
    {
        var xmlFile = GameSettingsFile();
        var values = new Dictionary<string, string>();
        if (xmlFile == null || !File.Exists(xmlFile))
            return new { available = false, filePath = "", values };

        string xml = File.ReadAllText(xmlFile);
        foreach (var keys in GfxKeyGroups)
        {
            var vals = keys.Select(k => ReadXmlValue(xml, k)).ToArray();
            if (vals.All(v => v != null)) values[keys[0]] = string.Join(",", vals!);
        }
        return new { available = true, filePath = xmlFile, values };
    }

    private void SaveOptionsFromWeb(JsonElement root)
    {
        bool tell = root.TryGetProperty("notify", out var n) && n.GetBoolean();
        var perf = root.GetProperty("perf");
        var gfx = root.TryGetProperty("gfx", out var gEl) ? gEl : default;
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);

        string console = perf.GetProperty("console").GetString() ?? "series-s";
        string res = perf.GetProperty("res").GetString() ?? "1440";
        if (res != SeriesSRes) _xRes = res;
        string dlss = perf.GetProperty("dlss").GetString() ?? "performance";
        string fg = perf.GetProperty("fg").GetString() ?? "0";
        string fgType = perf.GetProperty("fgType").GetString() ?? "auto";
        string fps = perf.GetProperty("fps").GetString() ?? "1000";
        string tex = perf.GetProperty("tex").GetString() ?? "medium";
        string faces = perf.GetProperty("faces").GetString() ?? "off";
        string water = perf.GetProperty("water").GetString() ?? "on";
        string mnk = perf.GetProperty("mnk").GetString() ?? "on";
        string preload = perf.GetProperty("preload").GetString() ?? "auto";

        if (game != null)
        {
            game.ConsoleProfile = console;
            game.DlssMode = dlss;
            game.FrameGeneration = fg != "0";
            if (fg != "0" && int.TryParse(fg, out int mult)) game.FrameGenerationMultiplier = mult;
            game.FrameGenerationType = fgType;
        }
        _settings.PreloadMode = preload;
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
                lines.Add("BRAVICE_MENU_RES=" + (res != SeriesSRes ? res : _xRes));
                lines.Add("BRAVICE_MENU_FPS=" + fps);
                if (game != null)
                {
                    lines.Add("BRAVICE_MENU_CONSOLE=" + game.ConsoleProfile);
                    lines.Add("BRAVICE_MENU_DLSS=" + game.DlssMode);
                    lines.Add("BRAVICE_MENU_FRAMEGEN=" + (game.FrameGeneration ? (Gpu.DlssPossible ? game.FrameGenerationMultiplier : 2).ToString() : "0"));
                    lines.Add("BRAVICE_MENU_FG_TYPE=" + game.FrameGenerationType);
                }
                if (tex == "medium") lines.Add("BRAVICE_TEXTURE_ROOM_PERCENT=75");
                if (tex == "low") { lines.Add("BRAVICE_TEXTURE_ROOM_PERCENT=70"); lines.Add("BRAVICE_LEVELS_ON_DEMAND=1"); }
                if (mnk == "on") lines.Add("BRAVICE_MNK=1");
                if (faces == "on") lines.Add("BRAVICE_LEAVE_OUT=" + HeatHazeOnly);
                if (water == "off") lines.Add("BRAVICE_WATER_LIGHT=0");
                File.WriteAllLines(f, lines);
                _settings.MenuWrittenUtc = File.GetLastWriteTimeUtc(f);
                Save();
            }
        }
        catch (Exception ex) { problems.Add(ex.Message); }

        var xmlFile = GameSettingsFile();
        if (xmlFile != null && File.Exists(xmlFile) && gfx.ValueKind == JsonValueKind.Object)
        {
            if (RuntimeProcesses().Length > 0) problems.Add(T("feche o jogo primeiro: ele grava as opções dele ao sair", "close the game first: it writes its options when it quits"));
            else
            {
                try
                {
                    string bak = xmlFile + ".bak-matport-original";
                    if (!File.Exists(bak)) File.Copy(xmlFile, bak);
                    string xml = File.ReadAllText(xmlFile);
                    foreach (var keys in GfxKeyGroups)
                    {
                        if (!gfx.TryGetProperty(keys[0], out var valEl)) continue;
                        var raw = valEl.GetString();
                        if (string.IsNullOrEmpty(raw)) continue;
                        var vals = raw.Split(',');
                        for (int i = 0; i < keys.Length && i < vals.Length; i++)
                            xml = Regex.Replace(xml, "<" + keys[i] + " value=\"[^\"]*\" />", "<" + keys[i] + " value=\"" + vals[i] + "\" />");
                    }
                    File.WriteAllText(xmlFile, xml);
                }
                catch (Exception ex) { problems.Add(ex.Message); }
            }
        }

        if (tell)
        {
            if (problems.Count == 0)
                SendJson(new { type = "toast", ok = true, message = T("Opções salvas! Valem na próxima vez que o jogo abrir.", "Options saved! They apply next time you play.") });
            else
                MessageBox.Show(this, T("Nem tudo foi salvo:\n", "Not everything was saved:\n") + string.Join("\n", problems), "BRA VIce");
        }
        PushState();
    }

    private bool AdoptMenuChoices()
    {
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        var f = PortSettingsFile;
        if (game == null || f == null || !File.Exists(f) || _settings.MenuWrittenUtc is not { } written) return false;
        if (File.GetLastWriteTimeUtc(f) <= written.AddSeconds(2)) return false;
        var saved = ReadPortSettings();
        bool changed = false;
        if (saved.TryGetValue("BRAVICE_MENU_CONSOLE", out var console) && console is "series-s" or "series-x" && console != game.ConsoleProfile) { game.ConsoleProfile = console; changed = true; }
        if (saved.TryGetValue("BRAVICE_MENU_DLSS", out var dlss) && dlss is "off" or "dlaa" or "quality" or "balanced" or "performance" && dlss != game.DlssMode) { game.DlssMode = dlss; changed = true; }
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
        if (saved.TryGetValue("BRAVICE_MENU_FG_TYPE", out var type) && type is "auto" or "dlss" or "fsr" && type != game.FrameGenerationType) { game.FrameGenerationType = type; changed = true; }
        _settings.MenuWrittenUtc = File.GetLastWriteTimeUtc(f);
        Save();
        return changed;
    }

    private void ApplyFpsDefaultsOnce()
    {
        if (_settings.FpsDefaults >= 1 || _applyingDefaults || RuntimeProcesses().Length > 0) return;
        _applyingDefaults = true;
        try
        {
            var xmlFile = GameSettingsFile();
            if (xmlFile != null && File.Exists(xmlFile))
            {
                string xml = File.ReadAllText(xmlFile);
                var oldDefault = new Dictionary<string, (string Old, string New)>
                {
                    ["lodScale"] = ("1.000000", "0.750000"),
                    ["smallCullThreshold"] = ("1.000000", "1.500000"),
                    ["grassLod"] = ("0.800000", "0.500000"),
                    ["shadowParticleShadows"] = ("true", "false"),
                };
                bool changed = false;
                foreach (var (k, d) in oldDefault)
                {
                    if (ReadXmlValue(xml, k) == d.Old)
                    {
                        xml = Regex.Replace(xml, "<" + k + " value=\"[^\"]*\" />", "<" + k + " value=\"" + d.New + "\" />");
                        changed = true;
                    }
                }
                if (changed) File.WriteAllText(xmlFile, xml);
            }
            _settings.FpsDefaults = 1;
            Save();
        }
        catch { }
        finally { _applyingDefaults = false; }
    }

    // ---- Tools, library, language, setup -------------------------------------------------------

    private void SetLanguage(string wanted)
    {
        if (_settings.Language == wanted) return;
        _settings.Language = wanted;
        Save();
        PushState();
    }

    private void SelectGameById(string id)
    {
        var g = _settings.Games.FirstOrDefault(x => x.Id == id);
        if (g == null) return;
        _selected = g;
        PushState();
    }

    private void HandleTool(string id)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        switch (id)
        {
            case "portFolder": if (ChooseMatportRepository(quiet: false)) PushState(); break;
            case "gameExe": PickGameExecutable(); break;
            case "pipelinesFolder": ChoosePipelinesFolder(); break;
            case "backgroundsFolder":
                var dir = Path.Combine(local, "MatportVI", "backgrounds");
                Directory.CreateDirectory(dir);
                OpenFolder(dir);
                break;
            case "dlss": RunDependencyScript("Get-NVIDIA-DLSS.cmd"); break;
            case "fsr": RunDependencyScript("Get-AMD-FSR.cmd"); break;
            case "logs": OpenFolder(Path.Combine(local, LarpCompat.AppFolder, "logs")); break;
            case "sendLog": PromptSendLog(crashed: _failure != null); break;
            case "saves": OpenFolder(Path.Combine(local, LarpCompat.AppFolder, "data", "7952987A", "saves")); break;
            case "reloadBg": SendJson(new { type = "reloadBg" }); break;
            case "setupAgain": Setup(true); break;
        }
    }

    private void SendModal(string kind, string title, string message, string tone = "info", string? confirmCmd = null, string? confirmText = null)
    {
        SendJson(new { type = "openModal", kind, title, message, tone, confirmCmd, confirmText });
    }

    private void Setup(bool force)
    {
        bool needPort = force || FindRepositoryRoot() == null;
        var matport = _settings.Games.FirstOrDefault(g => g.IsMatport);
        bool needExe = force || matport == null || !File.Exists(matport.ExecutablePath);
        if (!needPort && !needExe) return;
        SendJson(new { type = "openModal", kind = "setup", dryRun = false });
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
            SendModal("alert", T("Arquivo inválido", "Invalid executable"), T("Esse não é o game_scarlett_master.exe. Selecione o executável principal na pasta do seu jogo.", "That is not game_scarlett_master.exe. Pick the main executable inside your game folder."), "warning");
            return false;
        }
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (game == null)
        {
            game = new GameEntry { Name = "GTA VI", IsMatport = true, ConsoleProfile = "series-s", DlssMode = "performance", FrameGeneration = Gpu.DlssPossible };
            _settings.Games.Insert(0, game);
        }
        game.ExecutablePath = path;
        game.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        _selected = game;
        var root = FindRepositoryRoot();
        if (root != null) try { File.WriteAllText(Path.Combine(root, "game-path.txt"), path); } catch { }
        Save();
        PushState();
        return true;
    }

    private void AddGame()
    {
        using var dialog = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", Title = T("Selecione o executável do jogo", "Select a game executable"), CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = Path.GetFullPath(dialog.FileName);
        if (Path.GetFileName(path).Equals("game_scarlett_master.exe", StringComparison.OrdinalIgnoreCase))
        {
            var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
            if (game != null) { game.ExecutablePath = path; game.WorkingDirectory = Path.GetDirectoryName(path) ?? ""; _selected = game; Save(); PushState(); return; }
        }
        if (_settings.Games.Any(g => string.Equals(g.ExecutablePath, path, StringComparison.OrdinalIgnoreCase)))
        {
            SendModal("alert", T("Jogo já adicionado", "Already in library"), T("Este jogo já está na sua biblioteca do BRA VIce.", "This game is already in your BRA VIce library."), "info");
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
        Save();
        PushState();
    }

    private void EditSelected()
    {
        var game = _selected;
        if (game == null) return;
        using var dialog = new GameEditForm(game, English);
        if (dialog.ShowDialog(this) == DialogResult.OK) { Save(); PushState(); }
    }

    private void RemoveSelected()
    {
        var game = _selected;
        if (game == null) return;
        SendModal(
            "confirm",
            T($"Remover {game.Name}?", $"Remove {game.Name}?"),
            T($"Remover {game.Name} da sua biblioteca? Os arquivos do jogo no disco não serão apagados.", $"Remove {game.Name} from your library? Game files on disk will not be deleted."),
            "danger",
            "confirmRemoveGame",
            T("Remover", "Remove"));
    }

    private void ConfirmRemoveSelected()
    {
        var game = _selected;
        if (game == null) return;
        _settings.Games.Remove(game);
        _selected = _settings.Games.FirstOrDefault();
        Save();
        PushState();
    }

    private void ToggleFavorite()
    {
        if (_selected == null) return;
        _selected.Favorite = !_selected.Favorite;
        Save();
        PushState();
    }

    // Always said, the default folder too: the play script gives it to larp as LARP_CACHE_DIR.
    private void UsePipelinesFolder() =>
        Environment.SetEnvironmentVariable("BRAVICE_CACHE_DIR", PipelinesFolder);

    private static (int Shaders, long PipelinesMb, bool Any) PipelinesIn(string folder)
    {
        try
        {
            folder = LarpCompat.LarpCacheIn(folder);
            int shaders = Directory.Exists(Path.Combine(folder, "shaders"))
                ? Directory.EnumerateFiles(Path.Combine(folder, "shaders"), "*", SearchOption.AllDirectories).Take(100_000).Count() : 0;
            long bytes = 0;
            var pipelines = Path.Combine(folder, "pipelines");
            if (Directory.Exists(pipelines))
                foreach (var f in Directory.EnumerateFiles(pipelines, "*", SearchOption.AllDirectories)) bytes += new FileInfo(f).Length;
            return (shaders, bytes >> 20, shaders > 0 || bytes > 0);
        }
        catch { return (0, 0, false); }
    }

    private void ChoosePipelinesFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = T("Selecione a pasta dos pipelines (a que tem as pastas \"shaders\" e \"pipelines\"), ou uma pasta vazia para guardá-los",
                "Select the pipelines folder (with \"shaders\" and \"pipelines\"), or an empty folder"),
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(PipelinesFolder) ? PipelinesFolder : "",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var chosen = dialog.SelectedPath;
        var name = Path.GetFileName(chosen.TrimEnd(Path.DirectorySeparatorChar)).ToLowerInvariant();
        if ((name == "shaders" || name == "pipelines") && Directory.GetParent(chosen) is { } up) chosen = up.FullName;
        var (shaders, mb, any) = PipelinesIn(chosen);
        _settings.PipelinesPath = string.Equals(Path.GetFullPath(chosen).TrimEnd('\\'), Path.GetFullPath(DefaultPipelinesFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : chosen;
        Save();
        UsePipelinesFolder();
        PushState();
        var larpDir = LarpCompat.LarpCacheIn(chosen);
        if (!string.Equals(larpDir, chosen, StringComparison.OrdinalIgnoreCase))
        {
            SendModal("alert", T("Pasta dos pipelines atualizada", "Pipelines folder updated"),
                T($"Esta é a pasta de cache do BRAVIce:\n{chosen}\n\nO larp usa outro formato de shaders e pipelines, então guarda os dele na subpasta:\n{larpDir}\n\n" + (any ? $"Já existem lá {shaders:N0} shaders traduzidos e {mb:N0} MB de pipelines." : "Ela será preenchida no próximo JOGAR (a primeira partida compila os pipelines uma vez)."),
                  $"This is BRAVIce's cache folder:\n{chosen}\n\nlarp uses another shader and pipeline format, so it keeps its own in the subfolder:\n{larpDir}\n\n" + (any ? $"It already holds {shaders:N0} translated shaders and {mb:N0} MB of pipelines." : "It fills on the next PLAY (the first start compiles the pipelines once).")),
                "success");
            return;
        }
        SendModal("alert",
            T("Pasta dos pipelines atualizada", "Pipelines folder updated"),
            any
                ? T($"Pasta selecionada:\n{chosen}\n\nEncontrados: {shaders:N0} shaders traduzidos e {mb:N0} MB de pipelines prontos para reutilização.", $"Selected folder:\n{chosen}\n\nFound: {shaders:N0} translated shaders and {mb:N0} MB of cached pipelines.")
                : T($"Pasta selecionada:\n{chosen}\n\nEla está vazia e será preenchida automaticamente a partir do próximo JOGAR.", $"Selected folder:\n{chosen}\n\nIt is empty and will be populated automatically on next PLAY."),
            "success");
    }

    private bool ChooseMatportRepository(bool quiet)
    {
        using var dialog = new FolderBrowserDialog { Description = T("Selecione a pasta do port (zip depois de extrair)", "Select the port's folder"), UseDescriptionForTitle = true };
        if (Directory.Exists(_settings.MatportRepositoryPath)) dialog.SelectedPath = _settings.MatportRepositoryPath;
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        if (!File.Exists(Path.Combine(dialog.SelectedPath, "scripts", "play-foxhound.ps1")))
        {
            SendModal("alert", T("Pasta do port inválida", "Invalid port folder"), T("Esta pasta não contém scripts/play-foxhound.ps1. Selecione a pasta extraída do BRA VIce.", "This folder does not contain scripts/play-foxhound.ps1. Pick the extracted BRA VIce folder."), "warning");
            return false;
        }
        _settings.MatportRepositoryPath = dialog.SelectedPath;
        Save();
        PushState();
        if (!quiet) SendModal("alert", T("Pasta do port salva", "Port folder saved"), dialog.SelectedPath, "success");
        return true;
    }

    // ---- Launch, script monitoring, warm, updater ----------------------------------------------

    private static Process[] RuntimeProcesses() =>
        [.. Process.GetProcessesByName("vodka"), .. Process.GetProcessesByName("larp")];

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
                    var diag = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(expected)!)!, "diag", Path.GetFileName(expected));
                    if (!string.IsNullOrWhiteSpace(actual) && (string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetFullPath(actual), Path.GetFullPath(diag), StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
                catch { }
            }
        }
        return false;
    }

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

    private bool ShadersPreparedFor(string runtimePath)
    {
        try
        {
            if (!File.Exists(PreloadMarker)) return false;
            var exe = new FileInfo(runtimePath);
            var key = File.ReadAllText(PreloadMarker).Trim();
            return key.StartsWith($"layer {exe.Length} {exe.LastWriteTimeUtc.Ticks} ", StringComparison.Ordinal);
        }
        catch { return false; }
    }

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
        catch { return null; }
    }

    private void WatchGame()
    {
        bool wasRunning = _gameRunning;
        bool running = IsGameWindowOpen();
        if (running)
        {
            if (!wasRunning) _promptedLogForSession = false;
            _sawGame = true;
            if (_minimizeOnGame)
            {
                _minimizeOnGame = false;
                WindowState = FormWindowState.Minimized;
            }
        }
        (string Step, long Made, long Total)? live;
        lock (_scriptLock) live = _live;
        var prep = live is { } l ? (l.Made, l.Total) : ReadPrep();
        string? step = live?.Step;
        bool changed = running != _gameRunning || prep != _prep || step != _prepStep || PlayStage != _shownStage;
        _gameRunning = running; _prep = prep; _prepStep = step; _shownStage = PlayStage;
        if (changed)
        {
            PushState();
            PushPausedState();
        }
        // Jogo acabou de fechar (e o script não está mais rodando): perguntar se deseja enviar a log!
        if (wasRunning && !running && !ScriptRunning && !_cancelled && !_promptedLogForSession)
        {
            _promptedLogForSession = true;
            PromptSendLog(crashed: _failure != null);
        }
    }

    private void FlushConsole()
    {
        if (_consoleNew.IsEmpty) return;
        while (_consoleNew.TryDequeue(out var line)) _consoleBuffer.Add(line);
        if (_consoleBuffer.Count > 500) _consoleBuffer.RemoveRange(0, _consoleBuffer.Count - 400);
        PushState();
    }

    private void LaunchSelected()
    {
        if (ScriptRunning) { CancelPreparation(); return; }
        var game = _selected;
        if (game == null) { Setup(false); return; }
        if (!File.Exists(game.ExecutablePath))
        {
            if (game.IsMatport) { if (!PickGameExecutable()) return; }
            else
            {
                MessageBox.Show(this, T("Executável não encontrado.", "Executable not found."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        try
        {
            if (game.IsMatport)
            {
                if (!Gpu.MemoryOk(this, T)) return;
                AdoptMenuChoices();
                LaunchMatport(game);
            }
            else
            {
                Process.Start(new ProcessStartInfo { FileName = game.ExecutablePath, Arguments = game.Arguments, WorkingDirectory = Directory.Exists(game.WorkingDirectory) ? game.WorkingDirectory : Path.GetDirectoryName(game.ExecutablePath)!, UseShellExecute = true });
                WindowState = FormWindowState.Minimized;
            }
            game.LastPlayedUtc = DateTime.UtcNow; game.LaunchCount++;
            Save();
            PushState();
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
        psi.ArgumentList.Add("-Build"); psi.ArgumentList.Add(_diagBuild ? "diag" : "release");
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        psi.ArgumentList.Add("-Dlss"); psi.ArgumentList.Add(game.DlssMode is "off" or "quality" or "balanced" or "performance" or "dlaa" ? game.DlssMode : "quality");
        psi.ArgumentList.Add("-FgType"); psi.ArgumentList.Add(game.FrameGenerationType is "auto" or "dlss" or "fsr" ? game.FrameGenerationType : "auto");
        psi.ArgumentList.Add(game.FrameGeneration ? "-FrameGen" : "-NoFrameGen");
        psi.ArgumentList.Add("-FrameGenX"); psi.ArgumentList.Add((game.FrameGenerationType == "fsr" ? 2 : Math.Clamp(game.FrameGenerationMultiplier, 2, 6)).ToString());
        if (game.ModMenu) psi.ArgumentList.Add("-Cheats");
        if (_settings.PreloadMode == "always") psi.ArgumentList.Add("-Preload");
        if (_settings.PreloadMode == "never") psi.ArgumentList.Add("-NoAutoPreload");
        psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        psi.StandardOutputEncoding = oem;
        psi.StandardErrorEncoding = oem;
        StartScript(psi);
    }

    private void StartScript(ProcessStartInfo psi)
    {
        _consoleBuffer.Clear();
        while (_consoleNew.TryDequeue(out _)) { }
        _consoleError = false;
        _startedUtc = DateTime.UtcNow;
        lock (_scriptLock)
        {
            _scriptTail.Clear();
            _live = null; _prepFailed = null; _failure = null; _gameLogPath = null;
            _sawGame = false; _cancelled = false; _starting = false; _promptedLogForSession = false;
            try
            {
                var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "logs");
                Directory.CreateDirectory(logs);
                _scriptLogPath = Path.Combine(logs, $"bravice-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                _scriptLog = new StreamWriter(_scriptLogPath, false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
            }
            catch { _scriptLog = null; _scriptLogPath = null; }
        }
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) ScriptLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) ScriptLine(e.Data); };
        p.Exited += (_, _) => { try { BeginInvoke(ScriptEnded); } catch { } };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _script = p;
        _minimizeOnGame = true;
    }

    private void ScriptLine(string line)
    {
        bool push = false;
        _consoleNew.Enqueue(Ansi.Replace(line, ""));
        lock (_scriptLock)
        {
            _scriptLog?.WriteLine(line);
            _scriptTail.Enqueue(line);
            while (_scriptTail.Count > 300) _scriptTail.Dequeue();
            var t = line.TrimStart();
            if (t.StartsWith("# preload: ")) t = t["# preload: ".Length..];
            Match m;
            if (t.StartsWith("Log: ")) { _gameLogPath = t[5..].Trim(); _starting = true; push = true; }
            else if ((m = ShadersLine.Match(t)).Success) { long n = long.Parse(m.Groups[1].Value); _live = ("shaders", n, m.Groups[3].Success ? n : 0); push = true; }
            else if ((m = ToMakeLine.Match(t)).Success) { _live = ("pipelines", 0, long.Parse(m.Groups[1].Value)); push = true; }
            else if ((m = PipelineProgressLine.Match(t)).Success && _live is { Step: "pipelines" }) { _live = ("pipelines", long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value)); push = true; }
            else if ((m = MadeLine.Match(t)).Success && _live is { Step: "pipelines" } made) { _live = ("pipelines", made.Total, made.Total); push = true; }
            else if ((m = LibraryStart.Match(t)).Success) { _live = ("library", 0, long.Parse(m.Groups[1].Value)); push = true; }
            else if ((m = LibraryLine.Match(t)).Success) { _live = ("library", long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value)); push = true; }
            else if ((m = PreloadEnd.Match(t)).Success) { if (m.Groups[2].Success) _prepFailed = int.Parse(m.Groups[2].Value); _live = null; push = true; }
            else if (_failure == null && (t.Contains("host GPU failure") || t.Contains("memory allocation of") || t.Contains("unhandled exception") || t.Contains("panicked at") || t.Contains("device removed") || t.Contains("SHA-256 mismatch") || t.Contains("0x887E0003")))
                _failure = Ansi.Replace(t, "");
        }
        long now = Environment.TickCount64;
        if (push && now - Interlocked.Read(ref _lastPush) > 250)
        {
            Interlocked.Exchange(ref _lastPush, now);
            try { BeginInvoke(WatchGame); } catch { }
        }
    }

    private void ScriptEnded()
    {
        try { _script?.WaitForExit(); } catch { }
        string[] tail;
        int code;
        lock (_scriptLock)
        {
            tail = _scriptTail.ToArray();
            try { code = _script?.ExitCode ?? 0; } catch { code = 0; }
            _scriptLog?.Dispose(); _scriptLog = null;
            _live = null;
        }
        _script = null;
        _minimizeOnGame = false;
        WatchGame();
        bool failed = !_cancelled && (!_sawGame || _failure != null || (code != 0 && !tail.Any(l => l.Contains("(the title ended)"))));
        if (failed)
        {
            _consoleError = true;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
        PushState();
        // Toda vez que o jogo fechar (ou encerrar com erro) e não foi cancelado manualmente: abrir popup de envio de log
        if (!_cancelled && (_sawGame || failed) && !_promptedLogForSession && !IsGameWindowOpen())
        {
            _promptedLogForSession = true;
            PromptSendLog(crashed: failed);
        }
    }

    // ---- Automated Diagnostic Log Sanitizer & GitHub Issues Relay Sender ----------------------

    private string? ResolveRelayUrl()
    {
        if (!string.IsNullOrWhiteSpace(LogRelayUrl)) return LogRelayUrl.Trim();
        var env = Environment.GetEnvironmentVariable("BRAVICE_RELAY_URL");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        foreach (var dir in new[] { AppContext.BaseDirectory, FindRepositoryRoot() })
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var f = Path.Combine(dir, "relay-url.txt");
            if (File.Exists(f))
            {
                try
                {
                    var txt = File.ReadAllText(f).Trim();
                    if (txt.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || txt.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        return txt;
                }
                catch { }
            }
        }
        return null;
    }

    private static string SanitizeLogText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var s = Ansi.Replace(raw, "");
        s = Regex.Replace(s, @"[A-Za-z]:\\Users\\[^\\\r\n""']+", @"C:\Users\<USER>", RegexOptions.IgnoreCase);
        var user = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(user) && user.Length >= 3)
            s = Regex.Replace(s, @"\b" + Regex.Escape(user) + @"\b", "<USER>", RegexOptions.IgnoreCase);
        var pc = Environment.MachineName;
        if (!string.IsNullOrWhiteSpace(pc) && pc.Length >= 3)
            s = Regex.Replace(s, @"\b" + Regex.Escape(pc) + @"\b", "<PC>", RegexOptions.IgnoreCase);
        return s;
    }

    private static string ReadTailSafe(string path, int maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length > maxBytes) fs.Seek(-maxBytes, SeekOrigin.End);
            using var sr = new StreamReader(fs, System.Text.Encoding.UTF8, true);
            return sr.ReadToEnd();
        }
        catch { return ""; }
    }

    // ---- Native Win32 Hardware & Disk P/Invoke (works on 100% of PCs even when WMI is disabled) ----
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint providerSignature, uint tableId, byte[]? buffer, uint bufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, ref STORAGE_PROPERTY_QUERY lpInBuffer,
        int nInBufferSize, byte[] lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, IntPtr lpInBuffer,
        int nInBufferSize, byte[] lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    private sealed record HardwareProfile(
        string Cpu,
        string Ram,
        string GpuDriver,
        string Storage,
        string Pagefile,
        string OsFriendly);

    private static string CleanMdCell(string s) =>
        string.IsNullOrWhiteSpace(s) ? "—" : s.Replace('|', '·').Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string DecodeDdrType(int smbios, int legacy = 0) => smbios switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => legacy switch
        {
            20 => "DDR",
            21 => "DDR2",
            24 => "DDR3",
            26 => "DDR4",
            _ => "RAM"
        }
    };

    private static string FormatGpuDriver(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "—";
        var digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length >= 5 && Gpu.Vendor.Equals("nvidia", StringComparison.OrdinalIgnoreCase))
        {
            var last5 = digits[^5..];
            return $"{last5[..3]}.{last5[3..]} ({raw})";
        }
        return raw;
    }

    private static string ReadAsciiZ(byte[] buf, int offset, int maxLen)
    {
        int end = offset;
        while (end < maxLen && end < buf.Length && buf[end] != 0) end++;
        return Encoding.ASCII.GetString(buf, offset, end - offset).Trim();
    }

    private static string ProbeDriveStorageNative(string? targetPath, string roleLabel)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(targetPath)) return "";
            var full = Path.GetFullPath(targetPath);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrWhiteSpace(root)) return "";
            var driveSpec = root.TrimEnd('\\'); // e.g. "C:"

            string sizePart = "";
            try
            {
                var di = new DriveInfo(root);
                if (di.IsReady)
                {
                    long totalGb = (long)Math.Round(di.TotalSize / (1024.0 * 1024.0 * 1024.0));
                    long freeGb = (long)Math.Round(di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0));
                    sizePart = $" · {totalGb} GB ({freeGb} GB livres)";
                }
            }
            catch { }

            int diskNum = -1;
            using (var hVol = CreateFile(@"\\.\" + driveSpec, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                var extBuf = new byte[64];
                if (!hVol.IsInvalid && DeviceIoControl(hVol, 0x00560000, IntPtr.Zero, 0, extBuf, extBuf.Length, out int ret, IntPtr.Zero) && ret >= 12)
                    diskNum = BitConverter.ToInt32(extBuf, 8);
            }

            string devPath = diskNum >= 0 ? $@"\\.\PhysicalDrive{diskNum}" : $@"\\.\{driveSpec}";
            string model = "";
            byte busType = 0;
            bool? seekPenalty = null;

            using (var hDev = CreateFile(devPath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (!hDev.IsInvalid)
                {
                    var outBuf = new byte[1024];
                    var qDev = new STORAGE_PROPERTY_QUERY { PropertyId = 0, QueryType = 0 };
                    if (DeviceIoControl(hDev, 0x002D1400, ref qDev, Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(), outBuf, outBuf.Length, out int ret, IntPtr.Zero) && ret >= 32)
                    {
                        int vendOff = BitConverter.ToInt32(outBuf, 12);
                        int prodOff = BitConverter.ToInt32(outBuf, 16);
                        busType = outBuf[28];
                        var vend = vendOff > 0 && vendOff < ret ? ReadAsciiZ(outBuf, vendOff, ret) : "";
                        var prod = prodOff > 0 && prodOff < ret ? ReadAsciiZ(outBuf, prodOff, ret) : "";
                        model = string.IsNullOrWhiteSpace(vend) || prod.StartsWith(vend, StringComparison.OrdinalIgnoreCase)
                            ? prod
                            : $"{vend} {prod}".Trim();
                    }

                    var qSeek = new STORAGE_PROPERTY_QUERY { PropertyId = 7, QueryType = 0 };
                    if (DeviceIoControl(hDev, 0x002D1400, ref qSeek, Marshal.SizeOf<STORAGE_PROPERTY_QUERY>(), outBuf, outBuf.Length, out int sRet, IntPtr.Zero) && sRet >= 9)
                        seekPenalty = outBuf[8] != 0;
                }
            }

            string mediaKind = busType == 17 ? "NVMe SSD"
                : seekPenalty == false ? (busType == 11 ? "SATA SSD" : busType == 7 ? "USB SSD" : "SSD")
                : seekPenalty == true ? "HDD"
                : model.Contains("NVME", StringComparison.OrdinalIgnoreCase) ? "NVMe SSD"
                : model.Contains("SSD", StringComparison.OrdinalIgnoreCase) ? "SSD"
                : "Disco";

            var desc = !string.IsNullOrWhiteSpace(model) ? $"{model} ({mediaKind}{sizePart})" : $"{mediaKind}{sizePart}";
            return $"{roleLabel} ({driveSpec}) → {desc}";
        }
        catch { return ""; }
    }

    private static HardwareProfile CollectHardwareProfile(string? gamePath, string? cachePath)
    {
        // 1. CPU: Native Registry first (works even with WMI disabled!) + WMI physical core enrichment
        string cpuName = "";
        int regMhz = 0;
        int regThreads = Environment.ProcessorCount;
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k0 = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            using var kAll = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor");
            if (k0 != null)
            {
                cpuName = (k0.GetValue("ProcessorNameString")?.ToString() ?? "").Trim();
                regMhz = Convert.ToInt32(k0.GetValue("~MHz") ?? 0);
            }
            if (kAll != null && kAll.SubKeyCount > 0) regThreads = kAll.SubKeyCount;
        }
        catch { }

        int physCores = 0;
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementObject o in s.Get())
            {
                if (string.IsNullOrWhiteSpace(cpuName)) cpuName = (o["Name"]?.ToString() ?? "").Trim();
                physCores = Convert.ToInt32(o["NumberOfCores"] ?? 0);
                int wThreads = Convert.ToInt32(o["NumberOfLogicalProcessors"] ?? 0);
                if (wThreads > 0) regThreads = wThreads;
                int wMhz = Convert.ToInt32(o["MaxClockSpeed"] ?? 0);
                if (regMhz <= 0 && wMhz > 0) regMhz = wMhz;
                break;
            }
        }
        catch { }

        var ghzPart = regMhz > 0 ? $" · {regMhz / 1000.0:0.00} GHz" : "";
        var corePart = physCores > 0 ? $"{physCores}C / {regThreads}T" : $"{regThreads} threads";
        string cpu = !string.IsNullOrWhiteSpace(cpuName) ? $"{cpuName} ({corePart}{ghzPart})" : $"{corePart}{ghzPart}";

        // 2. RAM: Raw SMBIOS Type 17 firmware table first (0 WMI dependency!) -> WMI fallback -> GlobalMemoryStatusEx fallback
        string ram = "";
        var sticks = new List<(double Gb, string Ddr, int ConfigMhz, int RatedMhz)>();
        try
        {
            uint sig = ((uint)'R' << 24) | ((uint)'S' << 16) | ((uint)'M' << 8) | 'B';
            uint sz = GetSystemFirmwareTable(sig, 0, null, 0);
            if (sz > 8 && sz < 512_000)
            {
                var buf = new byte[sz];
                if (GetSystemFirmwareTable(sig, 0, buf, sz) == sz)
                {
                    int len = BitConverter.ToInt32(buf, 4);
                    int pos = 8;
                    int end = Math.Min(buf.Length, 8 + len);
                    while (pos + 4 <= end)
                    {
                        byte type = buf[pos];
                        byte sLen = buf[pos + 1];
                        if (sLen < 4 || pos + sLen > end) break;
                        if (type == 17 && sLen >= 0x17)
                        {
                            ushort rawSize = BitConverter.ToUInt16(buf, pos + 0x0C);
                            double gb = 0;
                            if (rawSize != 0 && rawSize != 0xFFFF)
                            {
                                if (rawSize == 0x7FFF && sLen >= 0x20) gb = BitConverter.ToUInt32(buf, pos + 0x1C) / 1024.0;
                                else if ((rawSize & 0x8000) != 0) gb = (rawSize & 0x7FFF) / (1024.0 * 1024.0);
                                else gb = rawSize / 1024.0;
                            }
                            if (gb > 0.1)
                            {
                                byte memType = buf[pos + 0x12];
                                int rated = BitConverter.ToUInt16(buf, pos + 0x15);
                                int cfg = sLen >= 0x22 ? BitConverter.ToUInt16(buf, pos + 0x20) : rated;
                                sticks.Add((gb, DecodeDdrType(memType), cfg, rated));
                            }
                        }
                        int strPos = pos + sLen;
                        while (strPos + 1 < end && !(buf[strPos] == 0 && buf[strPos + 1] == 0)) strPos++;
                        pos = strPos + 2;
                    }
                }
            }
        }
        catch { }

        if (sticks.Count == 0)
        {
            try
            {
                using var s = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, MemoryType FROM Win32_PhysicalMemory");
                foreach (ManagementObject o in s.Get())
                {
                    double gb = Convert.ToUInt64(o["Capacity"] ?? 0UL) / (1024.0 * 1024.0 * 1024.0);
                    int smbios = Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0);
                    int legacy = Convert.ToInt32(o["MemoryType"] ?? 0);
                    int cfgMhz = Convert.ToInt32(o["ConfiguredClockSpeed"] ?? 0);
                    int ratedMhz = Convert.ToInt32(o["Speed"] ?? 0);
                    if (gb > 0.1) sticks.Add((gb, DecodeDdrType(smbios, legacy), cfgMhz, ratedMhz));
                }
            }
            catch { }
        }

        if (sticks.Count > 0)
        {
            double totalGb = Math.Round(sticks.Sum(x => x.Gb));
            var ddr = sticks.Select(x => x.Ddr).FirstOrDefault(x => x != "RAM") ?? "RAM";
            int activeMhz = sticks.Max(x => x.ConfigMhz > 0 ? x.ConfigMhz : x.RatedMhz);
            int ratedMhz = sticks.Max(x => x.RatedMhz);
            var layout = sticks.Count > 1 && sticks.All(x => Math.Abs(x.Gb - sticks[0].Gb) < 0.5)
                ? $"{sticks.Count}× {Math.Round(sticks[0].Gb):0} GB"
                : string.Join(" + ", sticks.Select(x => $"{Math.Round(x.Gb):0} GB"));
            var speedStr = activeMhz > 0 && activeMhz < 20000
                ? (ratedMhz > activeMhz && ratedMhz < 20000 ? $" · {activeMhz} MHz (perfil {ratedMhz} MHz)" : $" · {activeMhz} MHz")
                : "";
            ram = $"{totalGb:0} GB ({layout}) · {ddr}{speedStr}";
        }
        else
        {
            var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref ms) && ms.ullTotalPhys > 0)
                ram = $"{Math.Round(ms.ullTotalPhys / (1024.0 * 1024.0 * 1024.0)):0} GB RAM";
            else
                ram = "Desconhecida";
        }

        // 3. GPU Driver: Native 64-bit Display Class Registry first -> WMI fallback
        string rawDrv = "";
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var cls = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls != null)
            {
                foreach (var sub in cls.GetSubKeyNames())
                {
                    if (!sub.StartsWith('0')) continue;
                    using var sk = cls.OpenSubKey(sub);
                    if (sk == null) continue;
                    var desc = (sk.GetValue("DriverDesc")?.ToString() ?? "").Trim();
                    var ver = (sk.GetValue("DriverVersion")?.ToString() ?? "").Trim();
                    if (!string.IsNullOrEmpty(ver) && !string.IsNullOrEmpty(desc)
                        && (desc.Contains(Gpu.Main, StringComparison.OrdinalIgnoreCase) || Gpu.Main.Contains(desc, StringComparison.OrdinalIgnoreCase)))
                    {
                        rawDrv = ver;
                        break;
                    }
                }
            }
        }
        catch { }

        if (string.IsNullOrEmpty(rawDrv))
        {
            try
            {
                using var s = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController");
                foreach (ManagementObject o in s.Get())
                {
                    var name = (o["Name"]?.ToString() ?? "").Trim();
                    var drv = (o["DriverVersion"]?.ToString() ?? "").Trim();
                    if (!string.IsNullOrEmpty(drv) && (name.Contains(Gpu.Main, StringComparison.OrdinalIgnoreCase) || Gpu.Main.Contains(name, StringComparison.OrdinalIgnoreCase)))
                    {
                        rawDrv = drv;
                        break;
                    }
                }
            }
            catch { }
        }
        string gpuDriver = FormatGpuDriver(rawDrv);

        // 4. Storage: Detect the EXACT physical disk where the game (and cache, if different drive) lives!
        string gameDisk = ProbeDriveStorageNative(gamePath, "Jogo");
        string cacheDisk = "";
        if (!string.IsNullOrWhiteSpace(gamePath) && !string.IsNullOrWhiteSpace(cachePath))
        {
            var gRoot = Path.GetPathRoot(Path.GetFullPath(gamePath));
            var cRoot = Path.GetPathRoot(Path.GetFullPath(cachePath));
            if (!string.Equals(gRoot, cRoot, StringComparison.OrdinalIgnoreCase))
                cacheDisk = ProbeDriveStorageNative(cachePath, "Shaders");
        }
        string storage = !string.IsNullOrWhiteSpace(gameDisk)
            ? (!string.IsNullOrWhiteSpace(cacheDisk) ? $"{gameDisk} · {cacheDisk}" : gameDisk)
            : ProbeDriveStorageNative(AppContext.BaseDirectory, "Sistema");
        if (string.IsNullOrWhiteSpace(storage)) storage = "Desconhecido";

        // 5. Pagefile: Native GlobalMemoryStatusEx first + optional per-drive WMI breakdown (fixed :0.0 format!)
        string pagefile = "";
        double nativePfGb = 0;
        {
            var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref ms) && ms.ullTotalPageFile > ms.ullTotalPhys)
                nativePfGb = (ms.ullTotalPageFile - ms.ullTotalPhys) / (1024.0 * 1024.0 * 1024.0);
        }
        try
        {
            var parts = new List<string>();
            long totalMb = 0;
            using var s = new ManagementObjectSearcher("SELECT Name, AllocatedBaseSize FROM Win32_PageFileUsage");
            foreach (ManagementObject o in s.Get())
            {
                var drive = (o["Name"]?.ToString() ?? "").Split(':')[0];
                long alloc = Convert.ToInt64(o["AllocatedBaseSize"] ?? 0L);
                totalMb += alloc;
                if (!string.IsNullOrEmpty(drive) && alloc > 0) parts.Add($"{drive}: {alloc / 1024.0:0.0} GB");
            }
            if (totalMb > 0) pagefile = $"{totalMb / 1024.0:0.0} GB ({string.Join(" + ", parts)})";
        }
        catch { }
        if (string.IsNullOrWhiteSpace(pagefile))
            pagefile = nativePfGb > 0.05 ? $"{nativePfGb:0.0} GB" : "Desativado / Automático";

        // 6. OS: Explicit 64-bit Registry view + Windows 11 build detection (>= 22000)
        string osFriendly = Environment.OSVersion.VersionString;
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key != null)
            {
                var prod = (key.GetValue("ProductName")?.ToString() ?? "Windows").Trim();
                var disp = (key.GetValue("DisplayVersion")?.ToString() ?? "").Trim();
                var buildStr = (key.GetValue("CurrentBuild")?.ToString() ?? "").Trim();
                var ubr = key.GetValue("UBR")?.ToString() ?? "";
                if (int.TryParse(buildStr, out int build) && build >= 22000)
                    prod = prod.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                osFriendly = $"{prod}{(disp.Length > 0 ? $" {disp}" : "")} (Build {buildStr}{(ubr.Length > 0 ? "." + ubr : "")})";
            }
        }
        catch { }

        return new HardwareProfile(
            CleanMdCell(cpu),
            CleanMdCell(ram),
            CleanMdCell(gpuDriver),
            CleanMdCell(storage),
            CleanMdCell(pagefile),
            CleanMdCell(osFriendly));
    }

    private sealed record CollectedLogs(
        string FileName,
        long FileSizeBytes,
        int TotalLines,
        int WarnErrorCount,
        string PrimaryPreviewLog,
        string? FullZipPath,
        long FullZipBytes,
        string ErrorLine);

    private static CollectedLogs CollectDiagnosticLogs(
        string? gameLogPath,
        string? scriptLogPath,
        string? failure,
        IReadOnlyList<string> consoleBuffer,
        string summaryHeader)
    {
        var logsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "logs");
        string? gameLog = !string.IsNullOrWhiteSpace(gameLogPath) && File.Exists(gameLogPath) ? gameLogPath : null;
        string? scriptLog = !string.IsNullOrWhiteSpace(scriptLogPath) && File.Exists(scriptLogPath) ? scriptLogPath : null;

        if (gameLog == null && Directory.Exists(logsDir))
        {
            var latestGame = Directory.EnumerateFiles(logsDir, "bravice-nvidia-*.log")
                .Concat(Directory.EnumerateFiles(logsDir, "bravice-amd-*.log"))
                .Concat(Directory.EnumerateFiles(logsDir, "bravice-intel-*.log"))
                .Select(p => new FileInfo(p))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .FirstOrDefault();
            if (latestGame != null) gameLog = latestGame.FullName;
        }
        if (scriptLog == null && Directory.Exists(logsDir))
        {
            var latestScript = Directory.EnumerateFiles(logsDir, "bravice-*.log")
                .Where(p => !Path.GetFileName(p).StartsWith("bravice-nvidia-", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(p).StartsWith("bravice-amd-", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(p).StartsWith("bravice-intel-", StringComparison.OrdinalIgnoreCase))
                .Select(p => new FileInfo(p))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .FirstOrDefault();
            if (latestScript != null) scriptLog = latestScript.FullName;
        }

        string primaryName = gameLog != null ? Path.GetFileName(gameLog) : scriptLog != null ? Path.GetFileName(scriptLog) : "bravice.log";
        long fileSize = gameLog != null ? new FileInfo(gameLog).Length : scriptLog != null ? new FileInfo(scriptLog).Length : 0;

        // Build 100% COMPLETE UNTRUNCATED .zip on disk (streaming line-by-line with privacy sanitization -> <4 MB RAM even for 300 MB logs!)
        string zipPath = Path.Combine(Path.GetTempPath(), $"bravice-full-log-{Guid.NewGuid():N}.zip");
        var headSb = new StringBuilder(14_000);
        var warnSb = new StringBuilder(24_000);
        var seenWarnKeys = new HashSet<string>(StringComparer.Ordinal);
        var tailQueue = new Queue<string>(160);
        int tailBytes = 0;
        const int maxTailBytes = 18_000;

        int lineCount = 0;
        int warnCount = 0;
        string lastError = !string.IsNullOrWhiteSpace(failure) ? SanitizeLogText(failure) : "";

        try
        {
            using var zipFs = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            using var archive = new ZipArchive(zipFs, ZipArchiveMode.Create, leaveOpen: false);

            // 1) Write PC & Port configuration summary inside the .zip
            var infoEntry = archive.CreateEntry("00-configuracao-pc-e-port.txt", CompressionLevel.Optimal);
            using (var iw = new StreamWriter(infoEntry.Open(), new UTF8Encoding(false)))
            {
                iw.WriteLine(summaryHeader);
            }

            // 2) Stream 100% of the game log (every single line from 1 to EOF!) into the .zip
            if (gameLog != null)
            {
                var gameEntry = archive.CreateEntry(Path.GetFileName(gameLog), CompressionLevel.Optimal);
                using var zw = new StreamWriter(gameEntry.Open(), new UTF8Encoding(false), 1 << 16);
                using var fs = new FileStream(gameLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8, true, 1 << 16);
                string? rawLine;
                while ((rawLine = sr.ReadLine()) != null)
                {
                    lineCount++;
                    var clean = SanitizeLogText(rawLine);
                    zw.WriteLine(clean);

                    if (headSb.Length < 11_000) headSb.AppendLine(clean);

                    bool isWarnOrErr = clean.Contains(" WARN ", StringComparison.Ordinal)
                        || clean.Contains(" ERROR ", StringComparison.Ordinal)
                        || clean.Contains("FATAL", StringComparison.OrdinalIgnoreCase)
                        || clean.Contains("panicked at", StringComparison.OrdinalIgnoreCase)
                        || clean.Contains("unhandled exception", StringComparison.OrdinalIgnoreCase)
                        || clean.Contains("device removed", StringComparison.OrdinalIgnoreCase)
                        || clean.Contains("host GPU failure", StringComparison.OrdinalIgnoreCase)
                        || clean.Contains("memory allocation of", StringComparison.OrdinalIgnoreCase)
                        || clean.Contains("0x887E0003", StringComparison.OrdinalIgnoreCase);

                    if (isWarnOrErr)
                    {
                        warnCount++;
                        if (string.IsNullOrEmpty(lastError) || clean.Contains(" ERROR ", StringComparison.Ordinal) || clean.Contains("FATAL", StringComparison.OrdinalIgnoreCase) || clean.Contains("panicked", StringComparison.OrdinalIgnoreCase))
                            lastError = clean.Length > 220 ? clean[..220] : clean;

                        var key = Regex.Replace(clean.Length > 140 ? clean[28..140] : clean, @"0x[0-9a-f]+|\d+", "#");
                        if (seenWarnKeys.Add(key) && warnSb.Length < 22_000)
                            warnSb.AppendLine($"[L{lineCount}] {clean}");
                    }

                    tailQueue.Enqueue(clean);
                    tailBytes += clean.Length + 1;
                    while (tailBytes > maxTailBytes && tailQueue.Count > 1)
                        tailBytes -= tailQueue.Dequeue().Length + 1;
                }
            }

            // 3) Stream 100% of the script log (play-foxhound.ps1) into the .zip
            if (scriptLog != null && File.Exists(scriptLog))
            {
                var scriptEntry = archive.CreateEntry(Path.GetFileName(scriptLog), CompressionLevel.Optimal);
                using var sw = new StreamWriter(scriptEntry.Open(), new UTF8Encoding(false), 1 << 15);
                using var sfs = new FileStream(scriptLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var ssr = new StreamReader(sfs, Encoding.UTF8, true, 1 << 15);
                string? sLine;
                while ((sLine = ssr.ReadLine()) != null)
                {
                    var clean = SanitizeLogText(sLine);
                    sw.WriteLine(clean);
                    if (gameLog == null)
                    {
                        lineCount++;
                        if (headSb.Length < 25_000) headSb.AppendLine(clean);
                    }
                }
            }
            else if (gameLog == null && consoleBuffer.Count > 0)
            {
                var memEntry = archive.CreateEntry("console-output.log", CompressionLevel.Optimal);
                using var mw = new StreamWriter(memEntry.Open(), new UTF8Encoding(false));
                foreach (var cLine in consoleBuffer)
                {
                    var clean = SanitizeLogText(cLine);
                    mw.WriteLine(clean);
                    lineCount++;
                    if (headSb.Length < 25_000) headSb.AppendLine(clean);
                }
            }
        }
        catch
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            zipPath = "";
        }

        long zipBytes = !string.IsNullOrEmpty(zipPath) && File.Exists(zipPath) ? new FileInfo(zipPath).Length : 0;

        var preview = new StringBuilder();
        preview.AppendLine($"=== INÍCIO / BOOT ({primaryName} · {fileSize / 1024.0 / 1024.0:0.00} MB · {lineCount:N0} linhas totais) ===");
        preview.AppendLine(headSb.ToString().TrimEnd());
        if (warnSb.Length > 0)
        {
            preview.AppendLine();
            preview.AppendLine($"=== WARN / ERROR ÚNICOS ({warnCount:N0} ocorrências totais, {seenWarnKeys.Count} tipos) ===");
            preview.AppendLine(warnSb.ToString().TrimEnd());
        }
        if (tailQueue.Count > 0 && gameLog != null)
        {
            preview.AppendLine();
            preview.AppendLine("=== ÚLTIMAS LINHAS DA SESSÃO ===");
            preview.AppendLine(string.Join("\n", tailQueue));
        }

        return new CollectedLogs(primaryName, fileSize, lineCount, warnCount, preview.ToString(), string.IsNullOrEmpty(zipPath) ? null : zipPath, zipBytes, lastError);
    }

    private void PromptSendLog(bool crashed)
    {
        if (!_webReady || IsDisposed) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        try { Activate(); } catch { }

        var game = _selected?.IsMatport == true ? _selected : _settings.Games.FirstOrDefault(g => g.IsMatport);
        var logsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LarpCompat.AppFolder, "logs");
        string fileName = !string.IsNullOrWhiteSpace(_gameLogPath) && File.Exists(_gameLogPath) ? Path.GetFileName(_gameLogPath) : "bravice.log";
        if (fileName == "bravice.log" && Directory.Exists(logsDir))
        {
            var latest = Directory.EnumerateFiles(logsDir, "*.log").Select(p => new FileInfo(p)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (latest != null) fileName = latest.Name;
        }

        SendJson(new
        {
            type = "openModal",
            kind = "sendLog",
            crashed,
            relayConfigured = ResolveRelayUrl() != null,
            logFileName = fileName,
            errorLine = SanitizeLogText(_failure ?? ""),
            gpu = Gpu.Main,
            profile = game?.ConsoleProfile == "series-x" ? "Series X" : "Series S",
            version = InstalledVersion(),
        });
    }

    private async Task SendDiagnosticLogAsync(string description, bool crashed, bool forceBrowser = false)
    {
        string? tempZipToClean = null;
        try
        {
            var game = _selected?.IsMatport == true ? _selected : _settings.Games.FirstOrDefault(g => g.IsMatport);
            string version = InstalledVersion();
            string profile = game?.ConsoleProfile == "series-x" ? "series-x" : "series-s";
            string dlss = game?.DlssMode ?? "off";
            string fg = game?.FrameGeneration == true ? $"{(Gpu.DlssPossible ? game.FrameGenerationMultiplier : 2)}x ({game.FrameGenerationType})" : "off";
            string modMenu = game?.ModMenu == true ? "on" : "off";
            var savedPort = ReadPortSettings();
            string resolution = profile == "series-s" ? "1080p (Series S)" : savedPort.GetValueOrDefault("BRAVICE_MENU_RES", "1440");
            string fpsCap = savedPort.GetValueOrDefault("BRAVICE_MENU_FPS", "1000") is var fc && fc is "30" or "60" ? $"{fc} FPS" : "Sem limite";
            string textures = savedPort.GetValueOrDefault("BRAVICE_LEVELS_ON_DEMAND", "") == "1" ? "Baixa" : savedPort.GetValueOrDefault("BRAVICE_TEXTURE_ROOM_PERCENT", "") == "75" ? "Média" : "Alta";
            string? relayUrl = forceBrowser ? null : ResolveRelayUrl();

            string? targetGamePath = !string.IsNullOrWhiteSpace(game?.ExecutablePath) ? game.ExecutablePath : FindRepositoryRoot();
            string? targetCachePath = PipelinesFolder;

            SendJson(new { type = "logProgress", label = T("Coletando hardware e compactando 100% da log…", "Collecting PC specs & compressing full log…") });

            var consoleSnapshot = _consoleBuffer.ToArray();
            var hw = await Task.Run(() => CollectHardwareProfile(targetGamePath, targetCachePath));

            string summaryTxt =
                $"BRA VIce Diagnostic Bundle ({DateTime.Now:yyyy-MM-dd HH:mm:ss})\n" +
                $"Versão: {version} | Perfil: {profile} ({resolution}) | Upscaling: {dlss} | FG: {fg} | Texturas: {textures} | FPS: {fpsCap} | ModMenu: {modMenu}\n" +
                $"CPU: {hw.Cpu}\nRAM: {hw.Ram}\nGPU: {Gpu.Main} ({Math.Round(Gpu.VramGb, 1)} GB VRAM) | Driver: {hw.GpuDriver}\n" +
                $"Armazenamento: {hw.Storage}\nPagefile: {hw.Pagefile}\nOS: {hw.OsFriendly}\n" +
                (!string.IsNullOrWhiteSpace(description) ? $"\nDescrição do jogador:\n{description}\n" : "");

            var logs = await Task.Run(() => CollectDiagnosticLogs(_gameLogPath, _scriptLogPath, _failure, consoleSnapshot, summaryTxt));
            tempZipToClean = logs.FullZipPath;

            if (!string.IsNullOrWhiteSpace(relayUrl))
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(4) };

                // Step A: Upload the 100% COMPLETE UNTRUNCATED .zip archive to /upload (up to 75 MB compressed = ~1 GB raw log!)
                string fullLogUrl = "";
                long uploadedZipBytes = 0;
                if (!string.IsNullOrEmpty(logs.FullZipPath) && File.Exists(logs.FullZipPath) && logs.FullZipBytes > 0 && logs.FullZipBytes <= 78_000_000)
                {
                    double zipMb = logs.FullZipBytes / (1024.0 * 1024.0);
                    SendJson(new
                    {
                        type = "logProgress",
                        label = zipMb >= 1.0
                            ? T($"Enviando log completa ({zipMb:0.1} MB compactados)…", $"Uploading full log ({zipMb:0.1} MB compressed)…")
                            : T($"Enviando log completa ({logs.FullZipBytes / 1024.0:0} KB)…", $"Uploading full log ({logs.FullZipBytes / 1024.0:0} KB)…")
                    });

                    var uploadEndpoint = relayUrl.TrimEnd('/') + "/upload";
                    var baseNoExt = Path.GetFileNameWithoutExtension(logs.FileName);
                    var zipName = $"{baseNoExt}-completo-{DateTime.UtcNow:HHmmss}.zip";

                    await using var zipStream = new FileStream(logs.FullZipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var upReq = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, uploadEndpoint);
                    upReq.Headers.Add("X-Bravice-Client", "BRAVIce-Launcher");
                    upReq.Headers.Add("X-Log-ZipName", zipName);
                    upReq.Content = new System.Net.Http.StreamContent(zipStream);
                    upReq.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");

                    try
                    {
                        using var upResp = await http.SendAsync(upReq);
                        var upBody = await upResp.Content.ReadAsStringAsync();
                        if (upResp.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(upBody))
                        {
                            using var upDoc = JsonDocument.Parse(upBody);
                            if (upDoc.RootElement.TryGetProperty("ok", out var uOk) && uOk.GetBoolean()
                                && upDoc.RootElement.TryGetProperty("downloadUrl", out var dlEl))
                            {
                                fullLogUrl = dlEl.GetString() ?? "";
                                uploadedZipBytes = logs.FullZipBytes;
                            }
                        }
                    }
                    catch { /* Se o /upload falhar, ainda publica a Issue com o resumo completo */ }
                }

                // Step B: Create the GitHub Issue with full hardware specs + direct link to 100% complete .zip + inline summary
                SendJson(new { type = "logProgress", label = T("Criando Issue no GitHub…", "Creating GitHub Issue…") });
                using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post, relayUrl);
                req.Headers.Add("X-Bravice-Client", "BRAVIce-Launcher");
                var payload = JsonSerializer.Serialize(new
                {
                    version,
                    gpu = CleanMdCell(Gpu.Main),
                    gpuDriver = hw.GpuDriver,
                    vendor = Gpu.Vendor,
                    vramGb = Math.Round(Gpu.VramGb, 1),
                    cpu = hw.Cpu,
                    ram = hw.Ram,
                    storage = hw.Storage,
                    pagefile = hw.Pagefile,
                    os = hw.OsFriendly,
                    consoleProfile = profile,
                    resolution,
                    dlssMode = dlss,
                    frameGen = fg,
                    fpsCap,
                    textures,
                    modMenu,
                    crashed,
                    errorLine = logs.ErrorLine,
                    description,
                    logFileName = logs.FileName,
                    logSizeBytes = logs.FileSizeBytes,
                    logTotalLines = logs.TotalLines,
                    logWarnCount = logs.WarnErrorCount,
                    fullLogUrl,
                    fullLogZipBytes = uploadedZipBytes,
                    log = logs.PrimaryPreviewLog,
                }, JsonOpts);
                req.Content = new System.Net.Http.StringContent(payload, Encoding.UTF8, "application/json");
                using var resp = await http.SendAsync(req);
                var respBody = await resp.Content.ReadAsStringAsync();

                bool parsedOk = false;
                string issueUrl = "", action = "created", errMsg = "";
                int issueNum = 0;
                try
                {
                    using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(respBody) ? "{}" : respBody);
                    var root = doc.RootElement;
                    parsedOk = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                    if (root.TryGetProperty("issueUrl", out var uEl)) issueUrl = uEl.GetString() ?? "";
                    if (root.TryGetProperty("issueNumber", out var nEl)) issueNum = nEl.GetInt32();
                    if (root.TryGetProperty("action", out var aEl)) action = aEl.GetString() ?? "created";
                    if (root.TryGetProperty("error", out var eEl)) errMsg = eEl.GetString() ?? "";
                }
                catch
                {
                    errMsg = respBody.Length > 180 ? respBody[..180] : respBody;
                }

                if (resp.IsSuccessStatusCode && parsedOk)
                {
                    SendJson(new { type = "logResult", ok = true, mode = "relay", issueUrl, issueNumber = issueNum, action });
                    return;
                }
                if (string.IsNullOrWhiteSpace(errMsg)) errMsg = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";
                SendJson(new { type = "logResult", ok = false, error = errMsg });
                return;
            }

            // Fallback automático (ou botão "Abrir no navegador"):
            string summary = !string.IsNullOrWhiteSpace(description)
                ? description.Split('\n')[0].Trim()
                : !string.IsNullOrWhiteSpace(logs.ErrorLine) ? logs.ErrorLine : T("Relatório de sessão", "Session report");
            if (summary.Length > 72) summary = summary[..72];
            string title = $"[{version} · {(profile == "series-x" ? "Series X" : "Series S")}] {summary}";

            if (!string.IsNullOrWhiteSpace(logs.PrimaryPreviewLog))
            {
                try { Clipboard.SetText(logs.PrimaryPreviewLog); } catch { }
            }

            string compactBody =
                (!string.IsNullOrWhiteSpace(description) ? $"### Descrição\n{description}\n\n" : "") +
                $"### Hardware & Sistema\n- **CPU:** {hw.Cpu}\n- **RAM:** {hw.Ram}\n- **GPU:** {Gpu.Main} ({Math.Round(Gpu.VramGb, 1)} GB VRAM · Driver {hw.GpuDriver})\n- **Armazenamento:** {hw.Storage}\n- **Pagefile:** {hw.Pagefile}\n- **OS:** {hw.OsFriendly}\n\n" +
                $"### Configurações do Port\n- **Versão:** `{version}` · **Perfil:** `{profile}` ({resolution}) · **Upscaling:** `{dlss}` · **FG:** `{fg}` · **Texturas:** `{textures}` · **FPS:** `{fpsCap}`\n\n" +
                $"### Log (`{logs.FileName}`)\n> Cole o resumo da log aqui com **Ctrl+V** ou arraste o arquivo da pasta `%LOCALAPPDATA%\\bravice\\logs`.";
            string url = $"{ProjectUrl}/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(compactBody)}";
            OpenUrl(url);
            SendJson(new { type = "logResult", ok = true, mode = "browser", issueUrl = url });
        }
        catch (Exception ex)
        {
            SendJson(new { type = "logResult", ok = false, error = ex.Message });
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempZipToClean))
            {
                try { if (File.Exists(tempZipToClean)) File.Delete(tempZipToClean); } catch { }
            }
        }
    }

    private void CancelPreparation()
    {
        if (PlayStage != "preparing") return;
        if (MessageBox.Show(this, T("Parar a preparação? O progresso já salvo é mantido.", "Stop preparation? Progress so far is kept."), "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _cancelled = true;
        try { _script?.Kill(entireProcessTree: true); } catch { }
    }

    private void Warm()
    {
        var root = FindRepositoryRoot();
        var game = _settings.Games.FirstOrDefault(g => g.IsMatport);
        if (root == null || game == null) { Setup(false); return; }
        if (MessageBox.Show(this, T("Compilar agora os shaders que o jogo já usou?", "Compile the shaders the game has used now?"), "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = root };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass"); psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(Path.Combine(root, "scripts", "play-foxhound.ps1"));
        psi.ArgumentList.Add("-Exe"); psi.ArgumentList.Add(game.ExecutablePath);
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        psi.ArgumentList.Add("-Dlss"); psi.ArgumentList.Add(game.DlssMode);
        psi.ArgumentList.Add("-Warm");
        try { Process.Start(psi); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "BRA VIce"); }
    }

    private string InstalledVersion()
    {
        try
        {
            var root = FindRepositoryRoot();
            if (root == null) return Version;
            var tag = Path.Combine(root, "runtime-tag.txt");
            if (File.Exists(tag)) { var t = File.ReadAllText(tag).Trim(); if (t.Length > 0) return t; }
            var m = Regex.Match(Path.GetFileName(root.TrimEnd('\\')), @"[-_ ]v?(\d+\.\d+(?:\.\d+)?(?:[-.][0-9A-Za-z.]+)?)$");
            if (m.Success) return "v" + m.Groups[1].Value;
        }
        catch { }
        return Version;
    }

    private async Task UpdatePort()
    {
        if (_update != null) return;
        var root = FindRepositoryRoot();
        if (root == null) { Setup(false); return; }
        if (RuntimeProcesses().Length > 0 || ScriptRunning)
        {
            MessageBox.Show(this, T("Feche o jogo (ou aguarde a preparação terminar) antes de atualizar.", "Close the game (or wait for preparation to finish) before updating."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _update = (0.05f, T("CONFERINDO…", "CHECKING…"));
        PushState();
        var temp = Path.Combine(Path.GetTempPath(), "bravice-update-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BRA-VIce-launcher");
            using var relDoc = JsonDocument.Parse(await http.GetStringAsync(LatestReleaseApi));
            var rel = relDoc.RootElement;
            string tag = rel.GetProperty("tag_name").GetString() ?? "";
            string title = rel.TryGetProperty("name", out var nm) && nm.GetString() is { Length: > 0 } n ? n : tag;
            var assets = rel.GetProperty("assets").EnumerateArray().Select(a => (
                Name: a.GetProperty("name").GetString() ?? "",
                Url: a.GetProperty("browser_download_url").GetString() ?? "",
                Size: a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0L)).ToList();
            var zip = assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            string current = InstalledVersion();
            _update = null;
            PushState();
            if (MessageBox.Show(this, T($"Atualizar o port para {title}?\n\nVersão instalada: {current}\nPasta: {root}", $"Update port to {title}?\n\nInstalled: {current}\nFolder: {root}"), "BRA VIce", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            Directory.CreateDirectory(temp);
            var zipFile = Path.Combine(temp, "port.zip");
            string zipUrl = zip.Url is { Length: > 0 } ? zip.Url : rel.GetProperty("zipball_url").GetString() ?? "";
            await Download(http, zipUrl, zipFile, zip.Size, 0f, 0.8f);
            _update = (0.85f, T("EXTRAINDO…", "EXTRACTING…"));
            PushState();
            var unpacked = Path.Combine(temp, "x");
            await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(zipFile, unpacked));
            var from = unpacked;
            while (Directory.GetFiles(from).Length == 0 && Directory.GetDirectories(from) is [var only]) from = only;
            File.WriteAllText(Path.Combine(from, "runtime-tag.txt"), tag);
            var backup = Path.Combine(root, "backups", "antes-atualizacao-" + string.Concat(tag.Split(Path.GetInvalidFileNameChars())));
            var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
            await Task.Run(() =>
            {
                foreach (var file in files)
                {
                    var rel2 = Path.GetRelativePath(from, file);
                    var to = Path.Combine(root, rel2);
                    if (KeptOnUpdate.Contains(rel2, StringComparer.OrdinalIgnoreCase) && File.Exists(to)) continue;
                    if (File.Exists(to)) { var b = Path.Combine(backup, rel2); Directory.CreateDirectory(Path.GetDirectoryName(b)!); File.Copy(to, b, true); }
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, true);
                }
            });
            _update = null;
            PushState();
            MessageBox.Show(this, T($"Port atualizado para {title}.", $"Port updated to {title}."), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _update = null;
            PushState();
            MessageBox.Show(this, T($"Não foi possível atualizar: {ex.Message}", $"Could not update: {ex.Message}"), "BRA VIce", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }
    }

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
                _update = (from + (upto - from) * (total > 0 ? (float)got / total : 0f), total > 0 ? T($"BAIXANDO {pct}%", $"DOWNLOADING {pct}%") : T($"BAIXANDO {got >> 20} MB", $"DOWNLOADING {got >> 20} MB"));
                PushState();
            }
        }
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

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (PlayStage == "preparing")
            try { _script?.Kill(entireProcessTree: true); } catch { }
        base.OnFormClosing(e);
    }
}
