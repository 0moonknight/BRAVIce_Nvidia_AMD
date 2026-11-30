// Matport VI launcher: picks console, resolution, texture quality, DLSS and frame generation,
// writes them into victory-settings.txt (the same file the in-game F1 menu saves) and starts
// scripts\play-nvidia.ps1. Built with the .NET Framework's csc.exe (see build.cmd).
// The look: a Leonida sunset drawn in code (sky, retro sun, sea, palms and a sketched alligator),
// all original art in that style.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class MatportLauncher
{
#if TEST
    // test_Matport_VI.exe: the copy where local fixes are tried first.
    const string Title = "TESTE â€” Matport VI â€” NVIDIA";
    internal const bool IsTest = true;
    const string Flavor = "test";
#else
    const string Title = "Matport VI â€” NVIDIA";
    internal const bool IsTest = false;
    const string Flavor = "main";
#endif
    // Only tried when nothing else is found (the PC this was made on).
    // Portable: the port's folder is the one this launcher is in (or above it), else the one chosen
    // before (%LOCALAPPDATA%\victory\launcher-root-*.txt), else asked for. The game's path is in
    // game-path.txt in the port's folder, asked for the first time.
    static string root;
    static string Root { get { if (root == null) root = FindRoot(); return root; } }

    static bool IsPort(string dir)
    {
        return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, @"scripts\play-nvidia.ps1"));
    }

    static string RootNote
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"victory\launcher-root-" + Flavor + ".txt");
        }
    }

    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory); d != null; d = d.Parent)
            if (IsPort(d.FullName)) return d.FullName;
        try
        {
            string saved = File.ReadAllText(RootNote).Trim().Trim('"');
            if (IsPort(saved)) return saved;
        }
        catch (Exception) { }
        using (var dlg = new FolderBrowserDialog())
        {
            dlg.Description = "Escolha a pasta do Matport (a que tem a pasta \"scripts\").";
            while (dlg.ShowDialog() == DialogResult.OK)
            {
                if (IsPort(dlg.SelectedPath))
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(RootNote));
                        File.WriteAllText(RootNote, dlg.SelectedPath);
                    }
                    catch (Exception) { }
                    return dlg.SelectedPath;
                }
                MessageBox.Show("Essa pasta nÃ£o tem scripts\\play-nvidia.ps1. Escolha a pasta do Matport.", Title);
            }
        }
        return null;
    }

    static string GamePathFile { get { return Path.Combine(Root, "game-path.txt"); } }
    internal static string RootFolder { get { return Root ?? ""; } }

    // The game's executable: from game-path.txt, else asked for; saved.
    static string FindGame()
    {
        try
        {
            foreach (string line in File.ReadAllLines(GamePathFile))
            {
                string p = line.Trim().Trim('"');
                if (p == "") continue;
                if (File.Exists(p)) return p;
                break;
            }
        }
        catch (Exception) { }
        string found = null;
        if (found == null)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Onde estÃ¡ o jogo? Escolha game_scarlett_master.exe";
                dlg.Filter = "game_scarlett_master.exe|game_scarlett_master.exe|Programas (*.exe)|*.exe";
                if (dlg.ShowDialog() != DialogResult.OK) return null;
                found = dlg.FileName;
            }
        }
        try { File.WriteAllText(GamePathFile, found + Environment.NewLine); }
        catch (Exception) { }
        return found;
    }

    static string SettingsFile { get { return Path.Combine(Root, "victory-settings.txt"); } }
    static string PreloadFile { get { return Path.Combine(Root, "launcher-preload.txt"); } }
    static string BindingsFile { get { return Path.Combine(Root, "bindings.ini"); } }

    // Keys this launcher owns in victory-settings.txt; every other line is kept as it is.
    static readonly string[] Owned = {
        "VICTORY_MENU_CONSOLE", "VICTORY_MENU_RES", "VICTORY_MENU_DLSS", "VICTORY_MENU_FRAMEGEN",
        "VICTORY_TEXTURE_ROOM_PERCENT", "VICTORY_LEVELS_ON_DEMAND", "VICTORY_OUTPUT_1080P",
        "VICTORY_MNK", "VICTORY_LEAVE_OUT", "VICTORY_CHEATS",
    };

    // Shaders the play script leaves out (VICTORY_LEAVE_OUT): the faces' mesh relocation and the
    // heat haze. Running the first puts faces where they belong (no black faces), a little slower.
    const string HeatHazeOnly = "731a39171b568298";

    internal static readonly Color Ink = Color.FromArgb(18, 12, 26);
    internal static readonly Color Bar = Color.FromArgb(11, 7, 17);
    internal static readonly Color Panel = Color.FromArgb(32, 22, 44);
    internal static readonly Color PanelHot = Color.FromArgb(48, 32, 66);
    internal static readonly Color Pink = Color.FromArgb(255, 79, 163);
    internal static readonly Color Orange = Color.FromArgb(255, 170, 80);
    internal static readonly Color Teal = Color.FromArgb(60, 220, 200);
    internal static readonly Color Soft = Color.FromArgb(244, 222, 255);
    internal static readonly Color Dim = Color.FromArgb(170, 150, 190);

    class Choice
    {
        public string Label, Value, Short;
        public Choice(string label, string value, string shortName) { Label = label; Value = value; Short = shortName; }
        public override string ToString() { return Label; }
    }

    static Form form;
    static ComboBox console_, res, tex, dlss, fg;
    static Label note, sensValue, gameLabel, savesLabel;
    static CheckBox preload, faces, mnk;
    static TrackBar sens;
    static ListBox backups;
    static readonly List<Control> pages = new List<Control>();
    static readonly List<TabLink> tabs = new List<TabLink>();

    // Opens a window that makes ahead the pipelines earlier runs drew with, through the play script
    // (`-Warm`), so with the same switches the game runs with: a translation made with other
    // switches is another pipeline, and the game would make its own again.
    static void Warm()
    {
        var answer = MessageBox.Show(
            "Compilar agora os shaders que o jogo jÃ¡ usou nesta pasta?\n\n" +
            "Usa as opÃ§Ãµes escolhidas. Pode levar de alguns minutos a mais de 1 hora e usa\n" +
            "quase todo o processador: nÃ£o jogue enquanto roda.\n" +
            "SÃ³ precisa ser feito de novo depois de atualizar o jogo, o driver da NVIDIA ou a pasta.\n" +
            "Pode fechar a janela no meio: o que jÃ¡ foi feito fica guardado.",
            Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        string GameExe = FindGame();
        if (GameExe == null) return;
        SaveChoices();
        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -NoExit -ExecutionPolicy Bypass -File \"" + Path.Combine(Root, @"scripts\play-nvidia.ps1") +
                        "\" -Exe \"" + GameExe + "\" -Dlss \"" + Value(dlss) + "\" -Warm",
            WorkingDirectory = Root,
            UseShellExecute = true,
        };
        try { Process.Start(start); }
        catch (Exception e) { MessageBox.Show("NÃ£o foi possÃ­vel iniciar:\n" + e.Message, Title); }
    }

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (Root == null || !Directory.Exists(Root))
        {
            MessageBox.Show("Pasta do Matport nÃ£o encontrada.", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        var saved = ReadSettings();

        form = new Form
        {
            Text = Title,
            FormBorderStyle = FormBorderStyle.FixedSingle,
            MaximizeBox = false,
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(1000, 640),
            BackColor = Ink,
            ForeColor = Soft,
            Font = new Font("Segoe UI", 10f),
        };
        try { form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        // The top bar: the name, the tabs, which build this is and the time.
        var bar = new Panel { Left = 0, Top = 0, Width = 1000, Height = 60, BackColor = Bar };
        form.Controls.Add(bar);
        bar.Controls.Add(new Logo { Left = 18, Top = 6, Width = 170, Height = 48 });
        string[] names = { "INÃCIO", "DESEMPENHO", "GRÃFICOS", "CONTROLES", "SAVES", "CONFIGURAÃ‡Ã•ES" };
        int tx = 196;
        for (int i = 0; i < names.Length; i++)
        {
            int page = i;
            var t = new TabLink { Text = names[i], Left = tx, Top = 0, Height = 60 };
            t.Width = TextRenderer.MeasureText(names[i], t.Font).Width + 18;
            t.Click += delegate { ShowPage(page); };
            bar.Controls.Add(t);
            tabs.Add(t);
            tx += t.Width + 2;
        }
        var pill = new Pill { Text = IsTest ? "TESTE" : "NVIDIA", Dot = IsTest ? Orange : Green, Top = 14, Height = 32 };
        pill.Width = TextRenderer.MeasureText(pill.Text, pill.Font).Width + 44;
        pill.Left = 920 - pill.Width;
        bar.Controls.Add(pill);
        var clock = new Label { Left = 928, Top = 18, Width = 66, Height = 24, ForeColor = Soft, BackColor = Bar, Font = new Font("Segoe UI Semibold", 12f), TextAlign = ContentAlignment.MiddleLeft };
        bar.Controls.Add(clock);
        clock.Text = DateTime.Now.ToString("HH:mm");
        var tick = new Timer { Interval = 5000 };
        tick.Tick += delegate { clock.Text = DateTime.Now.ToString("HH:mm"); };
        tick.Start();

        for (int i = 0; i < names.Length; i++)
        {
            var p = new Panel { Left = 0, Top = 60, Width = 1000, Height = 580, BackColor = Ink, Visible = false };
            form.Controls.Add(p);
            pages.Add(p);
        }
        BuildPerformance(pages[1], saved);
        BuildGraphics(pages[2]);
        BuildControls(pages[3], saved);
        BuildSaves(pages[4]);
        BuildSettings(pages[5]);
        BuildHome(pages[0]);
        Refresh();
        ShowPage(0);
        // ("--tab=<n>": opens on that tab, for checking a page.)
        foreach (var a in Environment.GetCommandLineArgs())
            if (a.StartsWith("--tab=")) { int n; if (int.TryParse(a.Substring(6), out n) && n >= 0 && n < pages.Count) ShowPage(n); }

        // Keys: Enter plays (from the home page), Ctrl+Tab and Ctrl+Shift+Tab change tabs, Esc closes.
        form.KeyPreview = true;
        form.KeyDown += (s, e) =>
        {
            if (e.Control && e.KeyCode == Keys.Tab) { ShowPage((Current() + (e.Shift ? pages.Count - 1 : 1)) % pages.Count); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) form.Close();
            else if (e.KeyCode == Keys.Enter && Current() == 0) { e.Handled = true; if (Launch()) form.Close(); }
        };
        Application.Run(form);
    }

    static int Current()
    {
        for (int i = 0; i < pages.Count; i++) if (pages[i].Visible) return i;
        return 0;
    }

    static void ShowPage(int page)
    {
        for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == page;
        for (int i = 0; i < tabs.Count; i++) { tabs[i].Active = i == page; tabs[i].Invalidate(); }
        if (page == 0) Refresh();
        if (page == 4) FillBackups();
        if (page == 2) LoadGraphics();
    }

    internal static readonly Color Green = Color.FromArgb(64, 200, 96);

    // ---- INÃCIO -------------------------------------------------------------------------------

    static ChipRow chipRow;

    static void BuildHome(Control page)
    {
        var hero = new Header { ShowName = false, Shade = true, Left = 0, Top = 0, Width = 1000, Height = 580 };
        page.Controls.Add(hero);
        Func<string, int, int, int, int, Font, Color, Label> add = (text, x, y, w, h, font, color) =>
        {
            var l = new Label { Text = text, Left = x, Top = y, Width = w, Height = h, Font = font, ForeColor = color, BackColor = Color.Transparent };
            hero.Controls.Add(l);
            return l;
        };
        string game = FindGameQuiet();
        add(game != null ? "SEU JOGO  Â·  INSTALADO" : "ESCOLHA O JOGO AO JOGAR", 56, 28, 600, 22,
            new Font("Segoe UI Semibold", 10f), game != null ? Green : Orange);
        add("Grand Theft Auto VI", 50, 48, 760, 62, new Font("Segoe UI", 34f, FontStyle.Bold), Color.White);
        add("Rockstar Games  Â·  pela camada Matport", 56, 108, 600, 24, new Font("Segoe UI", 11f), Color.FromArgb(200, 200, 210));
        var status = new StatusLine { Hero = hero, Left = 54, Top = 140, Width = 820, Height = 54, Text = LastSession() };
        hero.Controls.Add(status);
        chipRow = new ChipRow { Hero = hero, Left = 54, Top = 200, Width = 900, Height = 34 };
        hero.Controls.Add(chipRow);
        var version = new Chip { Hero = hero, Left = 54, Top = 246, Height = 34, Text = "â‡„  Pasta: " + Path.GetFileName(Root) + "  Â·  trocar", Strong = true };
        version.Width = TextRenderer.MeasureText(version.Text, version.Font).Width + 34;
        version.Click += delegate { ChooseRoot(); };
        version.Cursor = Cursors.Hand;
        hero.Controls.Add(version);

        var play = new Tile { Hero = hero, Primary = true, Text = "JOGAR", Sub = IsTest ? "Matport TESTE" : "Matport NVIDIA", Left = 52, Top = 330, Width = 400, Height = 200 };
        play.Click += delegate { if (Launch()) form.Close(); };
        hero.Controls.Add(play);

        string[] tiles = { "Desempenho", "GrÃ¡ficos", "Controles", "Saves", "ConfiguraÃ§Ãµes", "Pasta do jogo" };
        string[] icons = { "pulse", "sliders", "pad", "disk", "gear", "folder" };
        for (int i = 0; i < tiles.Length; i++)
        {
            int n = i;
            var t = new Tile { Hero = hero, Text = tiles[i], Icon = icons[i], Left = 466 + (i % 3) * 162, Top = 330 + (i / 3) * 104, Width = 152, Height = 96 };
            t.Click += delegate
            {
                if (n < 5) ShowPage(n + 1);
                else if (n == 99) OpenFolder(LogsFolder());
                else OpenGameFolder();
            };
            hero.Controls.Add(t);
        }
        hero.Controls.Add(new HintBar { Hero = hero, Left = 52, Top = 542, Width = 900, Height = 30 });
    }

    // Another port folder (the main, the test, another version): remembered for the launchers
    // outside a port folder, and the launcher starts again with it.
    static void ChooseRoot()
    {
        using (var dlg = new FolderBrowserDialog())
        {
            dlg.Description = "Escolha a pasta do Matport (a que tem a pasta \"scripts\").";
            dlg.SelectedPath = Root;
            if (dlg.ShowDialog() != DialogResult.OK || !IsPort(dlg.SelectedPath)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RootNote));
                File.WriteAllText(RootNote, dlg.SelectedPath);
            }
            catch (Exception) { }
            Application.Restart();
            Environment.Exit(0);
        }
    }

    static string LogsFolder()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"victory\logs");
    }

    // The last run of this folder, from its log: the frame rate in play (lines with title memory
    // being copied, which loading screens and menus have little of).
    static string LastSession()
    {
        try
        {
            var dir = new DirectoryInfo(LogsFolder());
            if (!dir.Exists) return "Nenhuma sessÃ£o ainda. Depois da primeira, a mediÃ§Ã£o aparece aqui.";
            string mine = "MENU_FILE=" + SettingsFile;
            var rx = new Regex(@"host: ([0-9.]+) fps, ([0-9.]+) ms/frame \(([0-9.]+) preparing: copies ([0-9.]+) ms ([0-9.]+) MB");
            foreach (var f in dir.GetFiles("victory-nvidia-*.log").OrderByDescending(x => x.LastWriteTime).Take(12))
            {
                string first;
                using (var r = new StreamReader(f.FullName)) first = r.ReadLine() ?? "";
                if (first.IndexOf(mine, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var fps = new List<double>();
                foreach (var line in File.ReadLines(f.FullName))
                {
                    if (line.IndexOf(" fps, ", StringComparison.Ordinal) < 0) continue;
                    var m = rx.Match(line);
                    if (!m.Success) continue;
                    double mb = double.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
                    if (mb > 10) fps.Add(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
                }
                var pt = CultureInfo.GetCultureInfo("pt-BR");
                string when = f.LastWriteTime.ToString("dd/MM HH:mm", pt);
                if (fps.Count < 3) return "Ãšltima sessÃ£o (" + when + "): curta demais para medir em jogo.";
                fps.Sort();
                double median = fps[fps.Count / 2], low = fps[fps.Count / 10];
                return "Ãšltima sessÃ£o (" + when + "): mediana " + median.ToString("0.0", pt) + " FPS em jogo  Â·  pior 10%: " +
                       low.ToString("0.0", pt) + " FPS  Â·  " + fps.Count + " mediÃ§Ãµes.\nF3 no jogo mostra o FPS, F1 abre o menu.";
            }
            return "Nenhuma sessÃ£o desta pasta ainda. Depois da primeira, a mediÃ§Ã£o aparece aqui.";
        }
        catch (Exception) { return "NÃ£o foi possÃ­vel ler a Ãºltima sessÃ£o."; }
    }

    // ---- DESEMPENHO ---------------------------------------------------------------------------

    static void BuildPerformance(Control page, Dictionary<string, string> saved)
    {
        AddTitle(page, "Desempenho", "OpÃ§Ãµes de imagem. As recomendadas sÃ£o as que rodaram melhor nesta mÃ¡quina.");
        int y = 96;
        console_ = AddRow(page, "CONSOLE", ref y,
            new Choice("Xbox Series S  (recomendado)", "series-s", "Series S"),
            new Choice("Xbox Series X  (mais pesado)", "series-x", "Series X"));
        res = AddRow(page, "RESOLUÃ‡ÃƒO (SERIES X)", ref y,
            new Choice("1440p nativo", "1440", "1440p"),
            new Choice("1080p â†’ 1440p", "1080to1440", "1080pâ†’1440p"),
            new Choice("4K  (3840 x 2160)", "4k", "4K"));
        // (2026-11-29: Alta made texture room short 7 of 103 times against 64 of 81 on MÃ©dia, and the
        // green cars and plain NPCs mostly went away.)
        tex = AddRow(page, "TEXTURAS", ref y,
            new Choice("Alta  (recomendado)", "high", "Texturas Alta"),
            new Choice("MÃ©dia  (placas de 6 GB; texturas podem atrasar)", "medium", "Texturas MÃ©dia"),
            new Choice("Baixa  (nÃ£o use: Ã¡reas na sombra ficam pretas)", "low", "Texturas Baixa"));
        dlss = AddRow(page, "DLSS", ref y,
            new Choice("DLAA  (melhor imagem)", "dlaa", "DLAA"),
            new Choice("Qualidade", "quality", "DLSS Qualidade"),
            new Choice("Equilibrado", "balanced", "DLSS Equilibrado"),
            new Choice("Desempenho  (recomendado)", "performance", "DLSS Desempenho"),
            new Choice("Desligado", "off", "Sem DLSS"));
        fg = AddRow(page, "GERAÃ‡ÃƒO DE QUADROS", ref y,
            new Choice("Desligada", "0", "Sem geraÃ§Ã£o de quadros"),
            new Choice("2x  (recomendado)", "2", "GeraÃ§Ã£o 2x"),
            new Choice("3x  (RTX 50)", "3", "GeraÃ§Ã£o 3x"),
            new Choice("4x  (RTX 50)", "4", "GeraÃ§Ã£o 4x"));

        faces = AddCheck(page, "Corrigir rostos (rostos no lugar certo, um pouco mais lento)", ref y,
            Get(saved, "VICTORY_LEAVE_OUT", "") == HeatHazeOnly);
        // The loading shaders and pipelines made before the game opens (`victory preload`).
        preload = AddCheck(page, "Preparar shaders de carregamento antes de abrir (alguns minutos)", ref y, File.Exists(PreloadFile));

        note = new Label { Left = 60, Top = y + 4, Width = 880, Height = 40, ForeColor = Dim, BackColor = Ink, Font = new Font("Segoe UI", 9.5f) };
        page.Controls.Add(note);

        // Every pipeline the runs wrote down, made once for this folder (the driver keeps them per
        // program path): about two hours on this PC, not while playing.
        var warm = new SunsetButton { Text = "COMPILAR SHADERS", Left = 60, Top = 500, Width = 230, Height = 50 };
        warm.Font = new Font("Segoe UI Black", 11f, FontStyle.Italic);
        warm.Click += delegate { Warm(); };
        page.Controls.Add(warm);

        Select(console_, Get(saved, "VICTORY_MENU_CONSOLE", "series-s"));
        Select(res, Get(saved, "VICTORY_MENU_RES", "1440"));
        Select(dlss, Get(saved, "VICTORY_MENU_DLSS", "performance"));
        Select(fg, Get(saved, "VICTORY_MENU_FRAMEGEN", "2"));
        string room = Get(saved, "VICTORY_TEXTURE_ROOM_PERCENT", "");
        Select(tex, Get(saved, "VICTORY_LEVELS_ON_DEMAND", "") == "1" ? "low" : room == "75" ? "medium" : "high");

        EventHandler changed = delegate { Refresh(); };
        console_.SelectedIndexChanged += changed;
        dlss.SelectedIndexChanged += changed;
        tex.SelectedIndexChanged += changed;
        fg.SelectedIndexChanged += changed;
        faces.CheckedChanged += changed;
    }

    // ---- GRÃFICOS -----------------------------------------------------------------------------

    // The game's own settings file (storage\settings\settings.xml under the title's data folder):
    // the levels the console build reads at start. Fewer objects drawn far away is less work for
    // the processor, which is what limits the frame rate here.
    static string GameSettingsFile()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"victory\data");
        if (!Directory.Exists(data)) return null;
        foreach (var title in Directory.GetDirectories(data))
        {
            var f = Path.Combine(title, @"storage\settings\settings.xml");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    // One graphics row: its key(s) in settings.xml and its box.
    class Knob
    {
        public string[] Keys;
        public ComboBox Box;
    }

    static readonly List<Knob> knobs = new List<Knob>();
    static Label graphicsNote;

    static void BuildGraphics(Control page)
    {
        AddTitle(page, "GrÃ¡ficos do jogo", "OpÃ§Ãµes do prÃ³prio jogo, como num jogo de PC. Valem na prÃ³xima vez que ele abrir; o arquivo original fica guardado.");
        string[] presets = { "MÃXIMO FPS", "EQUILIBRADO", "QUALIDADE", "ORIGINAL" };
        for (int i = 0; i < presets.Length; i++)
        {
            int n = i;
            var b = new SunsetButton { Text = presets[i], Primary = i == 0, Left = 60 + i * 170, Top = 96, Width = 160, Height = 42 };
            b.Font = new Font("Segoe UI Black", 9.5f, FontStyle.Italic);
            b.Click += delegate { Preset(n); };
            page.Controls.Add(b);
        }
        var apply = new SunsetButton { Text = "SALVAR", Left = 760, Top = 96, Width = 180, Height = 42 };
        apply.Font = new Font("Segoe UI Black", 10.5f, FontStyle.Italic);
        apply.Click += delegate { SaveGraphics(true); };
        page.Controls.Add(apply);

        // The rows scroll inside their own area.
        var list = new Panel { Left = 0, Top = 148, Width = 1000, Height = 432, AutoScroll = true, BackColor = Ink };
        page.Controls.Add(list);
        int y = 6;
        Func<string, string, string, Choice> c = (text, value, note) => new Choice(note == "" ? text : text + "  (" + note + ")", value, "");

        Section(list, "DISTÃ‚NCIA E DETALHE  Â·  o que mais pesa no processador", ref y);
        AddKnob(list, "DistÃ¢ncia de detalhe", ref y, new[] { "lodScale" },
            c("0,50", "0.500000", "mÃ¡ximo FPS"), c("0,60", "0.600000", ""), c("0,75", "0.750000", ""), c("0,85", "0.850000", ""), c("1,00", "1.000000", "original"), c("1,25", "1.250000", "mais pesado"));
        AddKnob(list, "Corte de objetos pequenos", ref y, new[] { "smallCullThreshold" },
            c("1,0", "1.000000", "original"), c("1,5", "1.500000", ""), c("2,0", "2.000000", ""), c("3,0", "3.000000", "mÃ¡ximo FPS"));
        AddKnob(list, "Grama", ref y, new[] { "grassLod" },
            c("0,3", "0.300000", "mÃ¡ximo FPS"), c("0,5", "0.500000", ""), c("0,8", "0.800000", "original"), c("1,0", "1.000000", ""));
        AddKnob(list, "Ãrvores com tesselaÃ§Ã£o", ref y, new[] { "treeTessellationEnabled" },
            c("Desligado", "false", "original"), c("Ligado", "true", "mais pesado"));
        AddKnob(list, "Danos nos veÃ­culos", ref y, new[] { "damageModelsEnabled" },
            c("Ligado", "true", "original"), c("Desligado", "false", "mais leve"));
        AddKnob(list, "ResoluÃ§Ã£o de decalques", ref y, new[] { "decorationResolutionShift" },
            c("Alta", "0", ""), c("MÃ©dia", "1", "original"), c("Baixa", "2", "mais leve"));

        Section(list, "SOMBRAS E EFEITOS", ref y);
        AddKnob(list, "Sombras de partÃ­culas", ref y, new[] { "shadowParticleShadows" },
            c("Ligadas", "true", "original"), c("Desligadas", "false", "mais leve"));
        AddKnob(list, "Sombras longas", ref y, new[] { "shadowLongShadows" },
            c("Desligadas", "false", "original"), c("Ligadas", "true", "mais pesado"));
        AddKnob(list, "Sombras de vidro colorido", ref y, new[] { "shadowAlphaTintedShadows" },
            c("Desligadas", "false", "original"), c("Ligadas", "true", ""));
        AddKnob(list, "OclusÃ£o de ambiente (amostras)", ref y, new[] { "ssroSampleCount" },
            c("1", "1", "mais leve"), c("2", "2", "original"), c("4", "4", "mais pesado"));
        AddKnob(list, "Volumetria sem limite", ref y, new[] { "volumetricsRaymarchResolutionUnclamped" },
            c("Desligada", "false", "original"), c("Ligada", "true", "mais pesado"));
        AddKnob(list, "Reflexos de lente", ref y, new[] { "lensFlaresScreenResDivExponent" },
            c("ResoluÃ§Ã£o cheia", "1", ""), c("Metade", "2", "original"), c("Um quarto", "3", "mais leve"));
        AddKnob(list, "Desfoque de movimento", ref y, new[] { "motionBlur" },
            c("Ligado", "true", "original"), c("Desligado", "false", ""));

        Section(list, "IMAGEM", ref y);
        AddKnob(list, "Filtro anisotrÃ³pico", ref y, new[] { "anisotropicFiltering" },
            c("Desligado", "0", "original"), c("2x", "2", ""), c("4x", "4", ""), c("8x", "8", ""), c("16x", "16", ""));
        AddKnob(list, "Nitidez", ref y, new[] { "sharpenEnabled" },
            c("Ligada", "true", "original"), c("Desligada", "false", ""));
        AddKnob(list, "Intensidade da nitidez", ref y, new[] { "sharpenIntensity" },
            c("0,5", "0.500000", ""), c("1,0", "1.000000", "original"), c("1,5", "1.500000", ""));
        AddKnob(list, "ViÃ©s de mipmap das texturas", ref y, new[] { "manualMipBias" },
            c("-1,5", "-1.500000", "original, mais nÃ­tido"), c("-1,0", "-1.000000", ""), c("-0,5", "-0.500000", ""), c("0", "0.000000", "mais leve"));

        Section(list, "ÃGUA E TEXTURAS", ref y);
        AddKnob(list, "Reflexo na Ã¡gua", ref y, new[] { "waterReflectionResX", "waterReflectionResY" },
            c("256 x 128", "256,128", "mais leve"), c("512 x 256", "512,256", "original"), c("1024 x 512", "1024,512", "mais pesado"));
        AddKnob(list, "Reflexo da Ã¡gua na tela", ref y, new[] { "waterReflectionSSR" },
            c("Ligado", "true", "original"), c("Desligado", "false", ""));
        AddKnob(list, "Texturas melhoradas por frame", ref y, new[] { "maxTexUpgradesPerFrame" },
            c("5", "5", "original"), c("10", "10", "chegam mais rÃ¡pido"), c("20", "20", ""));

        graphicsNote = new Label { Left = 60, Top = y + 4, Width = 880, Height = 40, ForeColor = Dim, BackColor = Ink, Font = new Font("Segoe UI", 9.5f) };
        list.Controls.Add(graphicsNote);
        LoadGraphics();
    }

    static void Section(Control page, string text, ref int y)
    {
        page.Controls.Add(new Label { Text = text, Left = 60, Top = y + 10, Width = 860, Height = 24, ForeColor = Green, BackColor = Ink, Font = new Font("Segoe UI Black", 10f) });
        y += 40;
    }

    static void AddKnob(Control page, string label, ref int y, string[] keys, params Choice[] choices)
    {
        var box = AddRow(page, label.ToUpperInvariant(), ref y, choices);
        y -= 8;
        knobs.Add(new Knob { Keys = keys, Box = box });
    }

    static string ReadXmlValue(string xml, string key)
    {
        var m = Regex.Match(xml, "<" + key + " value=\"([^\"]*)\" />");
        return m.Success ? m.Groups[1].Value : null;
    }

    // The values the file holds now, chosen in the rows (a value not offered: left as it is).
    static void LoadGraphics()
    {
        var f = GameSettingsFile();
        if (graphicsNote == null) return;
        if (f == null)
        {
            graphicsNote.Text = "O arquivo de opÃ§Ãµes do jogo aparece depois da primeira vez que o jogo abre.";
            return;
        }
        string xml = File.ReadAllText(f);
        foreach (var k in knobs)
        {
            var vals = k.Keys.Select(key => ReadXmlValue(xml, key)).ToArray();
            if (vals.Any(v => v == null)) { k.Box.Enabled = false; continue; }
            string want = string.Join(",", vals);
            Select(k.Box, want);
            if (k.Box.SelectedItem == null || Value(k.Box) != want) k.Box.SelectedIndex = -1;
        }
        graphicsNote.Text = "Arquivo: " + f;
    }

    // MÃ¡ximo FPS / Equilibrado / Qualidade / Original: by the first key of each row; rows not named
    // keep what they show.
    static void Preset(int n)
    {
        var sets = new[]
        {
            new Dictionary<string, string> {
                { "lodScale", "0.500000" }, { "smallCullThreshold", "3.000000" }, { "grassLod", "0.300000" }, { "treeTessellationEnabled", "false" },
                { "damageModelsEnabled", "false" }, { "decorationResolutionShift", "2" }, { "shadowParticleShadows", "false" }, { "shadowLongShadows", "false" },
                { "shadowAlphaTintedShadows", "false" }, { "ssroSampleCount", "1" }, { "volumetricsRaymarchResolutionUnclamped", "false" },
                { "lensFlaresScreenResDivExponent", "3" }, { "motionBlur", "false" }, { "waterReflectionResX", "256,128" }, { "waterReflectionSSR", "false" },
            },
            new Dictionary<string, string> {
                { "lodScale", "0.750000" }, { "smallCullThreshold", "1.500000" }, { "grassLod", "0.500000" }, { "treeTessellationEnabled", "false" },
                { "damageModelsEnabled", "true" }, { "decorationResolutionShift", "1" }, { "shadowParticleShadows", "false" }, { "shadowLongShadows", "false" },
                { "ssroSampleCount", "2" }, { "lensFlaresScreenResDivExponent", "2" }, { "motionBlur", "true" }, { "waterReflectionResX", "512,256" },
                { "waterReflectionSSR", "true" }, { "anisotropicFiltering", "8" },
            },
            new Dictionary<string, string> {
                { "lodScale", "1.000000" }, { "smallCullThreshold", "1.000000" }, { "grassLod", "1.000000" }, { "treeTessellationEnabled", "true" },
                { "damageModelsEnabled", "true" }, { "decorationResolutionShift", "0" }, { "shadowParticleShadows", "true" }, { "shadowLongShadows", "true" },
                { "shadowAlphaTintedShadows", "true" }, { "ssroSampleCount", "4" }, { "lensFlaresScreenResDivExponent", "1" }, { "motionBlur", "true" },
                { "waterReflectionResX", "1024,512" }, { "waterReflectionSSR", "true" }, { "anisotropicFiltering", "16" }, { "maxTexUpgradesPerFrame", "10" },
            },
            new Dictionary<string, string> {
                { "lodScale", "1.000000" }, { "smallCullThreshold", "1.000000" }, { "grassLod", "0.800000" }, { "treeTessellationEnabled", "false" },
                { "damageModelsEnabled", "true" }, { "decorationResolutionShift", "1" }, { "shadowParticleShadows", "true" }, { "shadowLongShadows", "false" },
                { "shadowAlphaTintedShadows", "false" }, { "ssroSampleCount", "2" }, { "volumetricsRaymarchResolutionUnclamped", "false" },
                { "lensFlaresScreenResDivExponent", "2" }, { "motionBlur", "true" }, { "anisotropicFiltering", "0" }, { "sharpenEnabled", "true" },
                { "sharpenIntensity", "1.000000" }, { "manualMipBias", "-1.500000" }, { "waterReflectionResX", "512,256" }, { "waterReflectionSSR", "true" },
                { "maxTexUpgradesPerFrame", "5" },
            },
        };
        foreach (var k in knobs)
        {
            string v;
            if (sets[n].TryGetValue(k.Keys[0], out v)) Select(k.Box, v);
        }
        if (graphicsNote != null) graphicsNote.Text = "PredefiniÃ§Ã£o escolhida. Clique em SALVAR, ou em JOGAR, que salva antes de abrir.";
    }

    // The rows into settings.xml, keeping a copy of the file as it was the first time.
    static void SaveGraphics(bool tell)
    {
        var f = GameSettingsFile();
        if (f == null || knobs.Count == 0) return;
        if (Process.GetProcessesByName("victory").Length > 0)
        {
            if (tell) MessageBox.Show("Feche o jogo primeiro: ele grava as opÃ§Ãµes dele ao sair.", Title);
            return;
        }
        try
        {
            string bak = f + ".bak-matport-original";
            if (!File.Exists(bak)) File.Copy(f, bak);
            string xml = File.ReadAllText(f);
            foreach (var k in knobs)
            {
                if (!k.Box.Enabled || k.Box.SelectedItem == null) continue;
                var vals = Value(k.Box).Split(',');
                for (int i = 0; i < k.Keys.Length && i < vals.Length; i++)
                    xml = Regex.Replace(xml, "<" + k.Keys[i] + " value=\"[^\"]*\" />", "<" + k.Keys[i] + " value=\"" + vals[i] + "\" />");
            }
            File.WriteAllText(f, xml);
            if (tell) MessageBox.Show("OpÃ§Ãµes grÃ¡ficas salvas. Valem na prÃ³xima vez que o jogo abrir.", Title);
        }
        catch (Exception e) { if (tell) MessageBox.Show("NÃ£o foi possÃ­vel salvar:\n" + e.Message, Title); }
    }

    // ---- CONTROLES ----------------------------------------------------------------------------

    static void BuildControls(Control page, Dictionary<string, string> saved)
    {
        AddTitle(page, "Controles", "Um controle Xbox funciona sempre. Teclado e mouse viram um controle que o jogo entende.");
        int y = 96;
        mnk = AddCheck(page, "Jogar com teclado e mouse", ref y, Get(saved, "VICTORY_MNK", "") == "1");
        mnk.CheckedChanged += delegate { Refresh(); };

        page.Controls.Add(new Label
        {
            Text = "SENSIBILIDADE DO MOUSE", Left = 60, Top = y + 10, Width = 230, Height = 24,
            ForeColor = Color.FromArgb(255, 150, 200), BackColor = Ink, Font = new Font("Segoe UI Semibold", 9.5f),
        });
        sens = new TrackBar { Left = 300, Top = y + 4, Width = 420, Minimum = 3, Maximum = 60, TickFrequency = 6, BackColor = Ink };
        sens.Value = Math.Max(sens.Minimum, Math.Min(sens.Maximum, (int)Math.Round(ReadSensitivity() * 100)));
        sensValue = new Label { Left = 730, Top = y + 10, Width = 120, Height = 24, ForeColor = Soft, BackColor = Ink };
        sens.ValueChanged += delegate { ShowSensitivity(); };
        page.Controls.Add(sens);
        page.Controls.Add(sensValue);
        ShowSensitivity();
        y += 60;

        var keys = new Label
        {
            Left = 60, Top = y, Width = 640, Height = 330, ForeColor = Soft, BackColor = Panel,
            Font = new Font("Consolas", 10.5f), Padding = new Padding(14), Text = KeysText(),
        };
        page.Controls.Add(keys);
        var edit = new SunsetButton { Text = "EDITAR TECLAS", Left = 720, Top = y, Width = 220, Height = 50 };
        edit.Font = new Font("Segoe UI Black", 11f, FontStyle.Italic);
        edit.Click += delegate
        {
            if (!File.Exists(BindingsFile))
            {
                MessageBox.Show("O arquivo de teclas Ã© criado na primeira vez que o jogo abre com teclado e mouse ligado.", Title);
                return;
            }
            try { Process.Start("notepad.exe", "\"" + BindingsFile + "\""); } catch { }
        };
        page.Controls.Add(edit);
        page.Controls.Add(new Label
        {
            Text = "Edite com o jogo fechado. Depois de salvar no Bloco de Notas, reabra o lanÃ§ador para ver as teclas novas.",
            Left = 720, Top = y + 60, Width = 220, Height = 90, ForeColor = Dim, BackColor = Ink, Font = new Font("Segoe UI", 9f),
        });
    }

    static readonly Dictionary<string, string> PadNames = new Dictionary<string, string>
    {
        { "MoveUp", "Andar (frente)" }, { "MoveDown", "Andar (trÃ¡s)" }, { "MoveLeft", "Andar (esquerda)" }, { "MoveRight", "Andar (direita)" },
        { "RT", "RT  acelerar / atirar" }, { "LT", "LT  frear / mirar" }, { "A", "A   correr / confirmar" }, { "B", "B   voltar" },
        { "X", "X   pular" }, { "Y", "Y   entrar em veÃ­culo" }, { "LB", "LB" }, { "RB", "RB" }, { "LS", "L3" }, { "RS", "R3" },
        { "Menu", "Menu" }, { "View", "View  mapa" },
    };

    static string KeysText()
    {
        if (!File.Exists(BindingsFile)) return "Teclas padrÃ£o: W A S D para andar, mouse para a cÃ¢mera,\nbotÃ£o esquerdo acelera/atira, F entra em veÃ­culos, Esc abre o menu.\n\n(O arquivo de teclas aparece depois da primeira vez com teclado e mouse.)";
        var sb = new System.Text.StringBuilder();
        foreach (var line in File.ReadAllLines(BindingsFile))
        {
            if (line.TrimStart().StartsWith("#") || line.IndexOf('=') < 0) continue;
            string key = line.Substring(0, line.IndexOf('=')).Trim();
            string val = line.Substring(line.IndexOf('=') + 1).Trim();
            string name;
            if (!PadNames.TryGetValue(key, out name)) continue;
            sb.AppendLine(name.PadRight(24) + val);
        }
        return sb.ToString();
    }

    static double ReadSensitivity()
    {
        try
        {
            foreach (var line in File.ReadAllLines(BindingsFile))
            {
                var t = line.Trim();
                if (t.StartsWith("Sensitivity", StringComparison.OrdinalIgnoreCase) && t.IndexOf('=') > 0)
                    return double.Parse(t.Substring(t.IndexOf('=') + 1).Trim(), CultureInfo.InvariantCulture);
            }
        }
        catch (Exception) { }
        return 0.135;
    }

    static void ShowSensitivity()
    {
        sensValue.Text = (sens.Value / 100.0).ToString("0.00", CultureInfo.GetCultureInfo("pt-BR")) + "  (padrÃ£o 0,13)";
    }

    static void SaveSensitivity()
    {
        if (!File.Exists(BindingsFile) || sens == null) return;
        try
        {
            var lines = File.ReadAllLines(BindingsFile).ToList();
            string v = "Sensitivity = " + (sens.Value / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
            int at = lines.FindIndex(l => l.Trim().StartsWith("Sensitivity", StringComparison.OrdinalIgnoreCase));
            if (at >= 0) lines[at] = v; else lines.Insert(0, v);
            File.WriteAllLines(BindingsFile, lines);
        }
        catch (Exception) { }
    }

    // ---- SAVES --------------------------------------------------------------------------------

    static string SavesFolder()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"victory\data");
        if (!Directory.Exists(data)) return null;
        foreach (var title in Directory.GetDirectories(data))
        {
            var s = Path.Combine(title, "saves");
            if (Directory.Exists(s)) return s;
        }
        return null;
    }

    static void BuildSaves(Control page)
    {
        AddTitle(page, "Saves", "CÃ³pias de seguranÃ§a do seu progresso. Feche o jogo antes de fazer ou restaurar um backup.");
        savesLabel = new Label { Left = 60, Top = 96, Width = 880, Height = 24, ForeColor = Dim, BackColor = Ink };
        page.Controls.Add(savesLabel);
        backups = new ListBox
        {
            Left = 60, Top = 130, Width = 560, Height = 360, BackColor = Panel, ForeColor = Soft,
            BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 11f), IntegralHeight = false,
        };
        page.Controls.Add(backups);
        var make = new SunsetButton { Text = "FAZER BACKUP AGORA", Primary = true, Left = 650, Top = 130, Width = 290, Height = 56 };
        make.Font = new Font("Segoe UI Black", 11f, FontStyle.Italic);
        make.Click += delegate { MakeBackup(); };
        var restore = new SunsetButton { Text = "RESTAURAR SELECIONADO", Left = 650, Top = 200, Width = 290, Height = 50 };
        restore.Font = new Font("Segoe UI Black", 10f, FontStyle.Italic);
        restore.Click += delegate { RestoreBackup(); };
        var open = new SunsetButton { Text = "ABRIR PASTA", Left = 650, Top = 264, Width = 290, Height = 50 };
        open.Font = new Font("Segoe UI Black", 10f, FontStyle.Italic);
        open.Click += delegate { var s = SavesFolder(); if (s != null) OpenFolder(Path.GetDirectoryName(s)); };
        page.Controls.Add(make);
        page.Controls.Add(restore);
        page.Controls.Add(open);
    }

    static void FillBackups()
    {
        if (backups == null) return;
        backups.Items.Clear();
        var s = SavesFolder();
        savesLabel.Text = s == null ? "Nenhum save ainda: ele aparece depois de jogar." : "Saves: " + s;
        if (s == null) return;
        foreach (var d in new DirectoryInfo(Path.GetDirectoryName(s)).GetDirectories("saves-*").OrderByDescending(d => d.CreationTime))
            backups.Items.Add(d.Name);
        if (backups.Items.Count > 0) backups.SelectedIndex = 0;
    }

    static bool GameRunning()
    {
        if (Process.GetProcessesByName("victory").Length == 0) return false;
        MessageBox.Show("Feche o jogo primeiro.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return true;
    }

    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static string MakeBackup(string prefix = "saves-backup-")
    {
        var s = SavesFolder();
        if (s == null || GameRunning()) return null;
        try
        {
            string to = Path.Combine(Path.GetDirectoryName(s), prefix + DateTime.Now.ToString("yyyy-MM-dd-HHmmss"));
            CopyFolder(s, to);
            FillBackups();
            return to;
        }
        catch (Exception e) { MessageBox.Show("NÃ£o foi possÃ­vel copiar:\n" + e.Message, Title); return null; }
    }

    static void RestoreBackup()
    {
        var s = SavesFolder();
        if (s == null || backups.SelectedItem == null || GameRunning()) return;
        string from = Path.Combine(Path.GetDirectoryName(s), (string)backups.SelectedItem);
        if (MessageBox.Show("Restaurar \"" + backups.SelectedItem + "\"?\n\nOs saves de agora sÃ£o guardados antes, como \"saves-antes-de-restaurar-...\".",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        if (MakeBackup("saves-antes-de-restaurar-") == null) return;
        try
        {
            foreach (var f in Directory.GetFiles(s)) File.Delete(f);
            foreach (var d in Directory.GetDirectories(s)) Directory.Delete(d, true);
            CopyFolder(from, s);
            FillBackups();
            MessageBox.Show("Save restaurado.", Title);
        }
        catch (Exception e) { MessageBox.Show("NÃ£o foi possÃ­vel restaurar:\n" + e.Message, Title); }
    }

    // ---- CONFIGURAÃ‡Ã•ES ------------------------------------------------------------------------

    static void BuildSettings(Control page)
    {
        AddTitle(page, "ConfiguraÃ§Ãµes", "Pastas que o lanÃ§ador usa. Nada aqui muda a imagem do jogo.");
        page.Controls.Add(new Label { Text = "PASTA DO MATPORT", Left = 60, Top = 100, Width = 300, Height = 22, ForeColor = Color.FromArgb(255, 150, 200), BackColor = Ink, Font = new Font("Segoe UI Semibold", 9.5f) });
        page.Controls.Add(new Label { Text = Root, Left = 60, Top = 124, Width = 880, Height = 24, ForeColor = Soft, BackColor = Ink });
        page.Controls.Add(new Label { Text = "JOGO (game_scarlett_master.exe)", Left = 60, Top = 166, Width = 400, Height = 22, ForeColor = Color.FromArgb(255, 150, 200), BackColor = Ink, Font = new Font("Segoe UI Semibold", 9.5f) });
        gameLabel = new Label { Left = 60, Top = 190, Width = 880, Height = 24, ForeColor = Soft, BackColor = Ink };
        page.Controls.Add(gameLabel);
        ShowGame();

        string[] labels = { "TROCAR JOGO", "PASTA DO JOGO", "PASTA DO MATPORT", "LOGS" };
        for (int i = 0; i < labels.Length; i++)
        {
            int n = i;
            var b = new SunsetButton { Text = labels[i], Left = 60 + i * 220, Top = 240, Width = 205, Height = 50 };
            b.Font = new Font("Segoe UI Black", 10f, FontStyle.Italic);
            b.Click += delegate
            {
                if (n == 0) ChooseGame();
                else if (n == 1) OpenGameFolder();
                else if (n == 2) OpenFolder(Root);
                else OpenFolder(LogsFolder());
            };
            page.Controls.Add(b);
        }
        page.Controls.Add(new Label
        {
            Text = "Para levar o Matport para outro PC, copie esta pasta inteira e abra o lanÃ§ador que estÃ¡ dentro dela:\n" +
                   "na primeira vez ele pede o game_scarlett_master.exe de lÃ¡.",
            Left = 60, Top = 320, Width = 880, Height = 50, ForeColor = Dim, BackColor = Ink, Font = new Font("Segoe UI", 9.5f),
        });

        // The F11 mod menu (VICTORY_CHEATS=1): off unless chosen here.
        page.Controls.Add(new Label { Text = "MOD MENU (F11 NO JOGO)", Left = 60, Top = 392, Width = 400, Height = 22, ForeColor = Green, BackColor = Ink, Font = new Font("Segoe UI Black", 10f) });
        int y = 416;
        cheatsBox = AddCheck(page, "Ativar cheats: curar, modo deus, procurado, consertar veÃ­culo, clima, horÃ¡rio, dinheiro, veÃ­culos", ref y,
            Get(ReadSettings(), "VICTORY_CHEATS", "") == "1");
        cheatsBox.CheckedChanged += delegate { Refresh(); };
        page.Controls.Add(new Label
        {
            Text = "Usa as funÃ§Ãµes do prÃ³prio jogo, conferidas byte a byte antes de cada uma; numa versÃ£o diferente do jogo o item\n" +
                   "aparece como indisponÃ­vel. Vale na prÃ³xima vez que o jogo abrir. FaÃ§a um backup dos saves antes (aba Saves).",
            Left = 60, Top = y + 2, Width = 880, Height = 44, ForeColor = Dim, BackColor = Ink, Font = new Font("Segoe UI", 9f),
        });
    }

    static CheckBox cheatsBox;

    static void ShowGame()
    {
        string g = FindGameQuiet();
        gameLabel.Text = g ?? "Ainda nÃ£o escolhido: o lanÃ§ador pergunta na primeira vez que vocÃª jogar.";
    }

    static void ChooseGame()
    {
        using (var dlg = new OpenFileDialog())
        {
            dlg.Title = "Onde estÃ¡ o jogo? Escolha game_scarlett_master.exe";
            dlg.Filter = "game_scarlett_master.exe|game_scarlett_master.exe|Programas (*.exe)|*.exe";
            if (dlg.ShowDialog() != DialogResult.OK) return;
            try { File.WriteAllText(GamePathFile, dlg.FileName + Environment.NewLine); } catch { }
        }
        ShowGame();
    }

    // The game's path from game-path.txt, without asking.
    static string FindGameQuiet()
    {
        try
        {
            foreach (string line in File.ReadAllLines(GamePathFile))
            {
                string p = line.Trim().Trim('"');
                if (p != "") return File.Exists(p) ? p : null;
            }
        }
        catch (Exception) { }
        return null;
    }

    static void OpenGameFolder()
    {
        string g = FindGameQuiet();
        if (g == null) { MessageBox.Show("Escolha o jogo em ConfiguraÃ§Ãµes primeiro.", Title); return; }
        OpenFolder(Path.GetDirectoryName(g));
    }

    static void OpenFolder(string path)
    {
        try { if (path != null && Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\""); } catch { }
    }

    // ---- shared pieces ------------------------------------------------------------------------

    static void AddTitle(Control page, string title, string sub)
    {
        page.Controls.Add(new Label { Text = title, Left = 56, Top = 22, Width = 880, Height = 44, ForeColor = Color.White, BackColor = Ink, Font = new Font("Segoe UI Black", 22f) });
        page.Controls.Add(new Label { Text = sub, Left = 60, Top = 64, Width = 880, Height = 24, ForeColor = Dim, BackColor = Ink, Font = new Font("Segoe UI", 10f) });
    }

    static ComboBox AddRow(Control page, string label, ref int y, params Choice[] choices)
    {
        page.Controls.Add(new Label
        {
            Text = label, Left = 60, Top = y + 7, Width = 230, Height = 22,
            ForeColor = Color.FromArgb(255, 150, 200), BackColor = Ink,
            Font = new Font("Segoe UI Semibold", 9.5f),
        });
        var box = new ComboBox
        {
            Left = 300, Top = y, Width = 420,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 28,
            BackColor = Panel,
            ForeColor = Soft,
            Font = new Font("Segoe UI", 10f),
        };
        box.DrawItem += DrawChoice;
        box.Items.AddRange(choices);
        box.SelectedIndex = 0;
        page.Controls.Add(box);
        y += 50;
        return box;
    }

    static CheckBox AddCheck(Control page, string text, ref int y, bool on)
    {
        var c = new CheckBox
        {
            Text = text, Left = 60, Top = y + 4, Width = 860, Height = 28,
            ForeColor = Soft, BackColor = Ink, FlatStyle = FlatStyle.Flat, Checked = on,
        };
        page.Controls.Add(c);
        y += 36;
        return c;
    }

    // Dark rows, the chosen one with a sunset bar on its left.
    static void DrawChoice(object sender, DrawItemEventArgs e)
    {
        var box = (ComboBox)sender;
        if (e.Index < 0) return;
        bool hot = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var back = new SolidBrush(!box.Enabled ? Color.FromArgb(26, 20, 32) : hot ? PanelHot : Panel))
            e.Graphics.FillRectangle(back, e.Bounds);
        if (hot)
            using (var bar = new LinearGradientBrush(e.Bounds, Pink, Orange, 90f))
                e.Graphics.FillRectangle(bar, e.Bounds.X, e.Bounds.Y, 4, e.Bounds.Height);
        var text = box.Items[e.Index].ToString();
        var color = box.Enabled ? Soft : Color.FromArgb(110, 95, 125);
        TextRenderer.DrawText(e.Graphics, text, box.Font, new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 10, e.Bounds.Height),
            color, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    static string Value(ComboBox box) { return ((Choice)box.SelectedItem).Value; }
    static string Short(ComboBox box) { return ((Choice)box.SelectedItem).Short; }

    static void Select(ComboBox box, string value)
    {
        for (int i = 0; i < box.Items.Count; i++)
            if (((Choice)box.Items[i]).Value == value) { box.SelectedIndex = i; return; }
    }

    // What the choices allow, and the chips on the home page.
    static void Refresh()
    {
        if (console_ == null) return;
        bool seriesS = Value(console_) == "series-s";
        res.Enabled = !seriesS;
        bool dlssOn = Value(dlss) != "off";
        fg.Enabled = dlssOn;
        if (!dlssOn) Select(fg, "0");
        if (note != null)
            note.Text = seriesS
                ? "Series S: imagem interna 720p, saÃ­da 1080p. Ã‰ o mais leve para o processador, o que limita o FPS nesta mÃ¡quina."
                : "Series X: mais resoluÃ§Ã£o e detalhe, mais pesado para o processador e para a memÃ³ria de vÃ­deo.";
        if (chipRow != null)
        {
            var parts = new List<string> { seriesS ? "Series S 720p" : "Series X " + Short(res), Short(dlss) };
            if (dlssOn) parts.Add(Short(fg));
            parts.Add(Short(tex));
            if (faces != null && faces.Checked) parts.Add("Rostos corrigidos");
            parts.Add(mnk != null && mnk.Checked ? "Teclado + mouse" : "Controle");
            if (cheatsBox != null && cheatsBox.Checked) parts.Add("Mod menu F11");
            chipRow.SetItems(parts);
        }
    }

    static Dictionary<string, string> ReadSettings()
    {
        var d = new Dictionary<string, string>();
        if (!File.Exists(SettingsFile)) return d;
        foreach (var line in File.ReadAllLines(SettingsFile))
        {
            int eq = line.IndexOf('=');
            if (eq > 0 && line.TrimStart().StartsWith("VICTORY_"))
                d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
        }
        return d;
    }

    static string Get(Dictionary<string, string> d, string key, string fallback)
    {
        string v;
        return d.TryGetValue(key, out v) && v != "" ? v : fallback;
    }

    static bool Launch()
    {
        string GameExe = FindGame();
        if (GameExe == null || !File.Exists(GameExe))
        {
            MessageBox.Show("Jogo nÃ£o encontrado. Escolha game_scarlett_master.exe.", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        SaveChoices();
        SaveGraphics(false);

        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(Root, @"scripts\play-nvidia.ps1") +
                        "\" -Exe \"" + GameExe + "\"" + " -Dlss \"" + Value(dlss) + "\"" + (preload.Checked ? " -Preload" : ""),
            WorkingDirectory = Root,
            UseShellExecute = true,
            // With the preload its progress is worth seeing.
            WindowStyle = preload.Checked ? ProcessWindowStyle.Normal : ProcessWindowStyle.Minimized,
        };
        try { Process.Start(start); }
        catch (Exception e)
        {
            MessageBox.Show("NÃ£o foi possÃ­vel iniciar:\n" + e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        return true;
    }

    // The choices into victory-settings.txt (what the play script and the F1 menu read).
    static void SaveChoices()
    {
        // Keep every line the launcher does not own (comments, F1 switches), then write its own.
        var lines = new List<string>();
        if (File.Exists(SettingsFile))
            foreach (var line in File.ReadAllLines(SettingsFile))
            {
                int eq = line.IndexOf('=');
                string key = eq > 0 ? line.Substring(0, eq).Trim() : "";
                if (!Owned.Contains(key)) lines.Add(line);
            }
        if (lines.Count == 0)
            lines.Add("# Saved by the F1 menu; applied over the play settings at every start (an empty value: unset).");
        lines.Add("VICTORY_MENU_CONSOLE=" + Value(console_));
        lines.Add("VICTORY_MENU_RES=" + Value(res));
        lines.Add("VICTORY_MENU_DLSS=" + Value(dlss));
        lines.Add("VICTORY_MENU_FRAMEGEN=" + Value(fg));
        // Textures. High: the play script's own share of the card. Medium: 75 %. Low: 70 % and only
        // the levels that are drawn get memory (VICTORY_LEVELS_ON_DEMAND=1).
        string t = Value(tex);
        if (t == "medium") lines.Add("VICTORY_TEXTURE_ROOM_PERCENT=75");
        if (t == "low") { lines.Add("VICTORY_TEXTURE_ROOM_PERCENT=70"); lines.Add("VICTORY_LEVELS_ON_DEMAND=1"); }
        if (mnk.Checked) lines.Add("VICTORY_MNK=1");
        // Unchecked: the play script's own list (faces' relocation and heat haze left out).
        if (faces.Checked) lines.Add("VICTORY_LEAVE_OUT=" + HeatHazeOnly);
        if (cheatsBox != null && cheatsBox.Checked) lines.Add("VICTORY_CHEATS=1");
        File.WriteAllLines(SettingsFile, lines);
        SaveSensitivity();
        // The preload choice is the launcher's own: kept in a file of its own, not as a switch.
        try
        {
            if (preload.Checked) File.WriteAllText(PreloadFile, "1");
            else if (File.Exists(PreloadFile)) File.Delete(PreloadFile);
        }
        catch { }
    }
}

// A tab of the top bar: its name, underlined with the sunset when it is the page shown.
// Shared drawing: rounded shapes, and what lies behind a control on the hero art.
static class UI
{
    internal static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // The part of the hero art under a control, so the control looks see-through.
    internal static void Behind(Graphics g, Control c, Header hero, Color fallback)
    {
        var art = hero == null ? null : hero.Art;
        if (art == null) { g.Clear(fallback); return; }
        g.DrawImage(art, new Rectangle(0, 0, c.Width, c.Height), new Rectangle(c.Left, c.Top, c.Width, c.Height), GraphicsUnit.Pixel);
    }
}

// Base of the see-through pieces on the hero.
class OnHero : Control
{
    public Header Hero;
    protected bool hover;

    public OnHero()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        ForeColor = Color.White;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected Graphics Begin(PaintEventArgs e)
    {
        var g = e.Graphics;
        UI.Behind(g, this, Hero, MatportLauncher.Ink);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        return g;
    }
}

// The last session: a green dot and two lines of grey text.
class StatusLine : OnHero
{
    public StatusLine() { Font = new Font("Segoe UI", 10.5f); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        using (var dot = new SolidBrush(MatportLauncher.Green)) g.FillEllipse(dot, 4, 8, 10, 10);
        var lines = (Text ?? "").Split('\n');
        using (var head = new Font("Segoe UI Semibold", 11f))
            TextRenderer.DrawText(g, lines[0], head, new Point(22, 2), Color.White);
        if (lines.Length > 1)
            TextRenderer.DrawText(g, lines[1], Font, new Point(22, 28), Color.FromArgb(190, 190, 200));
    }
}

// A rounded pill with text, outlined; Strong: filled darker, for the folder switch.
class Chip : OnHero
{
    public bool Strong;
    public Chip() { Font = new Font("Segoe UI Semibold", 10f); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var path = UI.Round(r, Strong ? 8 : (Height - 3) / 2f))
        {
            using (var fill = new SolidBrush(Color.FromArgb(Strong ? (hover ? 225 : 200) : 150, 24, 22, 30))) g.FillPath(fill, path);
            using (var pen = new Pen(Color.FromArgb(hover ? 140 : 80, 255, 255, 255), 1f)) g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// The choices in use as a row of pills.
class ChipRow : OnHero
{
    List<string> items = new List<string>();
    public ChipRow() { Font = new Font("Segoe UI Semibold", 10f); }

    public void SetItems(List<string> list) { items = list; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        float x = 1;
        foreach (var s in items)
        {
            float w = TextRenderer.MeasureText(s, Font).Width + 30;
            if (x + w > Width) break;
            var r = new RectangleF(x, 1, w, Height - 3);
            using (var path = UI.Round(r, (Height - 3) / 2f))
            {
                using (var fill = new SolidBrush(Color.FromArgb(150, 24, 22, 30))) g.FillPath(fill, path);
                using (var pen = new Pen(Color.FromArgb(80, 255, 255, 255), 1f)) g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, s, Font, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            x += w + 10;
        }
    }
}

// A tile of the home page: dark glass with a line icon and its name. Primary: the play tile, a green
// band with the play mark and "JOGAR" at its foot.
class Tile : OnHero
{
    public bool Primary;
    public string Icon, Sub;

    public Tile() { Cursor = Cursors.Hand; Font = new Font("Segoe UI Semibold", 11.5f); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using (var path = UI.Round(r, 12))
        {
            if (Primary)
            {
                var clip = g.Clip;
                g.SetClip(path);
                using (var shade = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillPath(shade, path);
                var band = new RectangleF(r.X, r.Y + r.Height * 0.30f, r.Width, r.Height * 0.70f + 1);
                using (var green = new LinearGradientBrush(band, Color.FromArgb(0, 40, 170, 70), Color.FromArgb(hover ? 255 : 235, 30, 150, 60), 90f))
                    g.FillRectangle(green, band);
                g.Clip = clip;
                var tri = new[] { new PointF(30, Height - 80), new PointF(30, Height - 40), new PointF(62, Height - 60) };
                using (var pen = new Pen(Color.White, 3f) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, tri);
                using (var big = new Font("Segoe UI", 28f, FontStyle.Bold))
                    TextRenderer.DrawText(g, Text, big, new Point(76, Height - 96), Color.White);
                using (var small = new Font("Segoe UI", 10.5f))
                    TextRenderer.DrawText(g, Sub ?? "", small, new Point(80, Height - 46), Color.FromArgb(230, 255, 255, 255));
                using (var pen = new Pen(Color.FromArgb(255, 120, 230, 140), 3f)) g.DrawPath(pen, path);
            }
            else
            {
                using (var fill = new SolidBrush(Color.FromArgb(hover ? 235 : 205, 22, 21, 28))) g.FillPath(fill, path);
                using (var pen = new Pen(hover ? MatportLauncher.Green : Color.FromArgb(40, 255, 255, 255), hover ? 2f : 1f)) g.DrawPath(pen, path);
                using (var pen = new Pen(Color.White, 2.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                    Draw(g, pen, Icon, 20, 16, 30);
                TextRenderer.DrawText(g, Text, Font, new Point(18, Height - 34), Color.White);
            }
        }
    }

    // Line icons in a size by size box at (x, y).
    static void Draw(Graphics g, Pen pen, string icon, float x, float y, float s)
    {
        var box = new RectangleF(x, y, s, s);
        switch (icon)
        {
            case "pulse":
                using (var p = UI.Round(box, 6)) g.DrawPath(pen, p);
                g.DrawLines(pen, new[] { new PointF(x + 4, y + s / 2), new PointF(x + 10, y + s / 2), new PointF(x + 13, y + 8), new PointF(x + 18, y + s - 8), new PointF(x + 21, y + s / 2), new PointF(x + s - 4, y + s / 2) });
                break;
            case "pad":
                using (var p = UI.Round(new RectangleF(x, y + 6, s + 6, s - 10), 10)) g.DrawPath(pen, p);
                g.DrawLine(pen, x + 8, y + s / 2 + 1, x + 14, y + s / 2 + 1);
                g.DrawLine(pen, x + 11, y + s / 2 - 2, x + 11, y + s / 2 + 4);
                g.DrawEllipse(pen, x + s - 6, y + s / 2 - 4, 3, 3);
                g.DrawEllipse(pen, x + s - 1, y + s / 2 + 1, 3, 3);
                break;
            case "disk":
                using (var p = UI.Round(box, 4)) g.DrawPath(pen, p);
                g.DrawRectangle(pen, x + 7, y, s - 14, 9);
                g.DrawRectangle(pen, x + 6, y + s - 12, s - 12, 12);
                break;
            case "gear":
                float cx = x + s / 2, cy = y + s / 2;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    g.DrawLine(pen, cx + (float)Math.Cos(a) * 10, cy + (float)Math.Sin(a) * 10, cx + (float)Math.Cos(a) * 15, cy + (float)Math.Sin(a) * 15);
                }
                g.DrawEllipse(pen, cx - 10, cy - 10, 20, 20);
                g.DrawEllipse(pen, cx - 4, cy - 4, 8, 8);
                break;
            case "sliders":
                for (int i = 0; i < 3; i++)
                {
                    float ly = y + 5 + i * 10, kx = x + (i == 1 ? s - 8 : 8);
                    g.DrawLine(pen, x, ly, x + s, ly);
                    g.DrawEllipse(pen, kx - 3, ly - 3, 6, 6);
                }
                break;
            case "doc":
                g.DrawLines(pen, new[] { new PointF(x + 4, y), new PointF(x + s - 8, y), new PointF(x + s, y + 8), new PointF(x + s, y + s), new PointF(x + 4, y + s), new PointF(x + 4, y) });
                for (int i = 0; i < 3; i++) g.DrawLine(pen, x + 10, y + 12 + i * 6, x + s - 6, y + 12 + i * 6);
                break;
            default:
                g.DrawLines(pen, new[] { new PointF(x, y + 4), new PointF(x + 11, y + 4), new PointF(x + 15, y + 9), new PointF(x + s + 4, y + 9), new PointF(x + s + 4, y + s - 2), new PointF(x, y + s - 2), new PointF(x, y + 4) });
                break;
        }
    }
}

// The keys at the foot of the home page, as keycaps.
class HintBar : OnHero
{
    public HintBar() { Font = new Font("Segoe UI", 10f); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Begin(e);
        string[,] items = { { "Enter", "Jogar" }, { "Ctrl+Tab", "Trocar aba" }, { "Esc", "Fechar" } };
        float x = 0;
        using (var cap = new Font("Segoe UI Semibold", 8.5f))
            for (int i = 0; i < items.GetLength(0); i++)
            {
                float kw = TextRenderer.MeasureText(items[i, 0], cap).Width + 14;
                var k = new RectangleF(x, 4, kw, Height - 9);
                using (var path = UI.Round(k, 6))
                {
                    using (var fill = new SolidBrush(Color.FromArgb(200, 40, 38, 48))) g.FillPath(fill, path);
                    using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255))) g.DrawPath(pen, path);
                }
                TextRenderer.DrawText(g, items[i, 0], cap, Rectangle.Round(k), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, items[i, 1], Font, new Point((int)(x + kw + 8), 5), Color.FromArgb(210, 210, 220));
                x += kw + 18 + TextRenderer.MeasureText(items[i, 1], Font).Width + 18;
            }
    }
}

// The build in use, top right: a dot and its name in a rounded outline.
class Pill : Control
{
    public Color Dot;
    public Pill()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Font = new Font("Segoe UI Semibold", 10f);
        BackColor = MatportLauncher.Bar;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = UI.Round(new RectangleF(1, 1, Width - 3, Height - 3), (Height - 3) / 2f))
        {
            using (var fill = new SolidBrush(Color.FromArgb(28, 27, 34))) g.FillPath(fill, path);
            using (var pen = new Pen(Color.FromArgb(70, 255, 255, 255))) g.DrawPath(pen, path);
        }
        using (var dot = new SolidBrush(Dot)) g.FillEllipse(dot, 14, Height / 2 - 4, 8, 8);
        TextRenderer.DrawText(g, Text, Font, new Point(28, (Height - Font.Height) / 2), Color.White);
    }
}

class TabLink : Control
{
    public bool Active;
    bool hover;

    public TabLink()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Font = new Font("Segoe UI Semibold", 10f);
        Cursor = Cursors.Hand;
        BackColor = MatportLauncher.Bar;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        var color = Active ? Color.White : hover ? MatportLauncher.Soft : MatportLauncher.Dim;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (Active)
            using (var bar = new SolidBrush(MatportLauncher.Green))
                e.Graphics.FillRectangle(bar, 12, Height - 4, Width - 24, 3);
    }
}

// The name in the top bar: "MAT" white and a sunset-filled "VI".
class Logo : Control
{
    public Logo()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = MatportLauncher.Bar;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var font = new Font("Segoe UI Black", 20f, FontStyle.Italic, GraphicsUnit.Pixel))
        using (var white = new SolidBrush(Color.White))
            g.DrawString("MATport", font, white, 0, 12);
        using (var path = new GraphicsPath())
        using (var family = new FontFamily("Impact"))
        {
            path.AddString("VI", family, 0, 42f, new PointF(96, 2), StringFormat.GenericTypographic);
            var b = path.GetBounds();
            using (var fill = new LinearGradientBrush(b, Color.FromArgb(255, 105, 185), Color.FromArgb(255, 180, 80), 90f))
                g.FillPath(fill, path);
        }
    }
}


// The banner: a Leonida sunset with a retro sun, the sea, palms and a sketched alligator, and the
// name, "MATport" in white and a big sunset-filled "VI".
class Header : Control
{
    Bitmap art;
    // Without the name (the home page writes its own), and darkened on the left for the text.
    public bool ShowName = true, Shade;

    public Header()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
    }

    // The art as drawn, for the see-through pieces on top of it.
    public Bitmap Art
    {
        get
        {
            if (art == null || art.Width != Width || art.Height != Height) Make();
            return art;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(Art, 0, 0);
    }

    // A picture of the user's own (launcher-background.jpg or .png in the port folder) instead of the
    // sunset, filling the area.
    static Bitmap Picture(int w, int h)
    {
        try
        {
            foreach (var name in new[] { "launcher-background.jpg", "launcher-background.png" })
            {
                var file = Path.Combine(MatportLauncher.RootFolder, name);
                if (!File.Exists(file)) continue;
                using (var img = Image.FromFile(file))
                {
                    var bmp = new Bitmap(w, h);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        float k = Math.Max(w / (float)img.Width, h / (float)img.Height);
                        float iw = img.Width * k, ih = img.Height * k;
                        g.DrawImage(img, (w - iw) / 2, (h - ih) / 2, iw, ih);
                    }
                    return bmp;
                }
            }
        }
        catch (Exception) { }
        return null;
    }

    void Make()
    {
        {
            if (art != null) art.Dispose();
            art = (Shade ? Picture(Width, Height) : null) ?? Draw(Width, Height, ShowName);
            if (Shade)
                using (var g = Graphics.FromImage(art))
                {
                    var left = new Rectangle(0, 0, Width * 7 / 10, Height);
                    using (var dark = new LinearGradientBrush(left, Color.FromArgb(235, 12, 8, 18), Color.FromArgb(0, 12, 8, 18), 0f))
                        g.FillRectangle(dark, left);
                    var low = new Rectangle(0, Height * 3 / 5, Width, Height * 2 / 5 + 1);
                    using (var dark = new LinearGradientBrush(low, Color.FromArgb(0, 12, 8, 18), Color.FromArgb(230, 12, 8, 18), 90f))
                        g.FillRectangle(dark, low);
                }
        }
    }

    static Bitmap Draw(int w, int h, bool showName)
    {
        var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            float horizon = h * 0.66f;
            bool test = MatportLauncher.IsTest;

            // Sky.
            var sky = new LinearGradientBrush(new RectangleF(0, 0, w, horizon + 1), Color.Black, Color.Black, 90f);
            sky.InterpolationColors = new ColorBlend
            {
                Colors = test
                    ? new[] { Color.FromArgb(14, 30, 48), Color.FromArgb(24, 110, 130), Color.FromArgb(110, 210, 190), Color.FromArgb(255, 210, 140) }
                    : new[] { Color.FromArgb(34, 12, 60), Color.FromArgb(120, 30, 120), Color.FromArgb(240, 80, 140), Color.FromArgb(255, 176, 96) },
                Positions = new[] { 0f, 0.35f, 0.72f, 1f },
            };
            g.FillRectangle(sky, 0, 0, w, horizon + 1);

            // A few stars high up.
            var rnd = new Random(7);
            using (var star = new SolidBrush(Color.FromArgb(150, 255, 240, 255)))
                for (int i = 0; i < 26; i++)
                {
                    float sx = (float)rnd.NextDouble() * w, sy = (float)rnd.NextDouble() * horizon * 0.35f;
                    float sz = 1f + (float)rnd.NextDouble() * 1.4f;
                    g.FillEllipse(star, sx, sy, sz, sz);
                }

            // The retro sun, cut by bands towards the sea.
            float sunR = h * 0.36f, sunX = w * 0.70f, sunY = horizon - sunR * 0.55f;
            var sunRect = new RectangleF(sunX - sunR, sunY - sunR, sunR * 2, sunR * 2);
            using (var glow = new GraphicsPath())
            {
                glow.AddEllipse(sunX - sunR * 1.7f, sunY - sunR * 1.7f, sunR * 3.4f, sunR * 3.4f);
                using (var gb = new PathGradientBrush(glow) { CenterColor = Color.FromArgb(110, 255, 200, 120), SurroundColors = new[] { Color.FromArgb(0, 255, 120, 160) } })
                    g.FillPath(gb, glow);
            }
            var oldClip = g.Clip;
            using (var bands = new Region(sunRect))
            {
                for (int i = 0; i < 6; i++)
                {
                    float by = sunY + sunR * (0.05f + i * 0.17f);
                    bands.Exclude(new RectangleF(sunRect.X, by, sunRect.Width, 2f + i * 1.3f));
                }
                g.Clip = bands;
                using (var sun = new LinearGradientBrush(sunRect, Color.FromArgb(255, 245, 170), Color.FromArgb(255, 90, 150), 90f))
                    g.FillEllipse(sun, sunRect);
                g.Clip = oldClip;
            }

            // Sea: darker towards us, with streaks of the sun's light.
            var sea = new LinearGradientBrush(new RectangleF(0, horizon, w, h - horizon), Color.FromArgb(60, 30, 110), Color.FromArgb(14, 10, 30), 90f);
            g.FillRectangle(sea, 0, horizon, w, h - horizon);
            using (var streak = new Pen(Color.FromArgb(140, 255, 170, 140), 2f))
                for (int i = 0; i < 9; i++)
                {
                    float sy = horizon + 5 + i * 6.5f;
                    float half = sunR * (0.9f - i * 0.08f);
                    g.DrawLine(streak, sunX - half, sy, sunX + half * 0.7f, sy);
                }

            // Palms: two on the left, one leaning in on the right.
            MakeArt.Palm(g, w * 0.07f, h + 6, h * 0.92f, w * 0.06f, 1.15f, Color.FromArgb(235, 16, 6, 30));
            MakeArt.Palm(g, w * 0.19f, h + 6, h * 0.70f, -w * 0.035f, 0.9f, Color.FromArgb(225, 22, 8, 40));
            MakeArt.Palm(g, w * 0.98f, h + 6, h * 0.80f, -w * 0.08f, 1.0f, Color.FromArgb(230, 16, 6, 30));

            // The shore the alligator lies on.
            using (var shore = new GraphicsPath())
            {
                shore.AddBezier(w * 0.30f, h, w * 0.45f, h - 30, w * 0.80f, h - 26, w * 0.93f, h);
                shore.CloseFigure();
                using (var sb = new SolidBrush(Color.FromArgb(240, 18, 8, 32)))
                    g.FillPath(sb, shore);
            }
            MakeArt.Alligator(g, new RectangleF(w * 0.40f, h - 58, w * 0.46f, 52));

            // The name.
            if (showName) {
            using (var shadow = new SolidBrush(Color.FromArgb(150, 10, 0, 20)))
            using (var white = new SolidBrush(Color.FromArgb(255, 250, 246, 255)))
            using (var font = new Font("Segoe UI Black", 34f, FontStyle.Italic, GraphicsUnit.Pixel))
            {
                g.DrawString("MATport", font, shadow, 28, 34);
                g.DrawString("MATport", font, white, 25, 31);
            }
            using (var path = new GraphicsPath())
            using (var family = new FontFamily("Impact"))
            {
                path.AddString("VI", family, 0, 96f, new PointF(0, 0), StringFormat.GenericTypographic);
                var m = new Matrix();
                m.Shear(-0.14f, 0f);
                m.Translate(212, 8, MatrixOrder.Append);
                path.Transform(m);
                using (var under = (GraphicsPath)path.Clone())
                {
                    var off = new Matrix();
                    off.Translate(4, 5);
                    under.Transform(off);
                    using (var deep = new SolidBrush(Color.FromArgb(170, 20, 0, 40)))
                        g.FillPath(deep, under);
                }
                using (var outline = new Pen(Color.FromArgb(255, 30, 8, 52), 7f) { LineJoin = LineJoin.Round })
                    g.DrawPath(outline, path);
                var b = path.GetBounds();
                var fill = new LinearGradientBrush(b, Color.White, Color.White, 90f);
                fill.InterpolationColors = new ColorBlend
                {
                    Colors = test
                        ? new[] { Color.FromArgb(230, 255, 250), Color.FromArgb(90, 230, 210), Color.FromArgb(255, 200, 110) }
                        : new[] { Color.FromArgb(255, 236, 250), Color.FromArgb(255, 105, 185), Color.FromArgb(255, 180, 80) },
                    Positions = new[] { 0f, 0.5f, 1f },
                };
                g.FillPath(fill, path);
                using (var shine = new Pen(Color.FromArgb(120, 255, 255, 255), 1.5f))
                    g.DrawPath(shine, path);
            }
            using (var small = new Font("Segoe UI Semibold", 11f, GraphicsUnit.Pixel))
            using (var sb = new SolidBrush(Color.FromArgb(220, 255, 215, 235)))
                g.DrawString(test ? "VERSÃƒO DE TESTE" : "NVIDIA RTX  Â·  LEONIDA", small, sb, 30, 82);
            }
        }
        return bmp;
    }
}

// Shapes shared by the banner.
static class MakeArt
{
    // A palm: a curved trunk and drooping fronds, filled in one colour.
    internal static void Palm(Graphics g, float x, float baseY, float height, float lean, float scale, Color color)
    {
        using (var brush = new SolidBrush(color))
        {
            var top = new PointF(x + lean, baseY - height);
            int n = 22;
            var left = new List<PointF>();
            var right = new List<PointF>();
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n;
                float px = x + lean * t * t + (float)Math.Sin(t * Math.PI) * height * 0.05f;
                float py = baseY - height * t;
                float w = (5f - 2.6f * t) * scale;
                left.Add(new PointF(px - w, py));
                right.Insert(0, new PointF(px + w, py));
            }
            left.AddRange(right);
            g.FillPolygon(brush, left.ToArray());
            // Rings on the trunk.
            using (var ring = new Pen(Color.FromArgb(60, 255, 150, 200), 1f))
                for (int i = 2; i < n - 1; i += 2)
                {
                    float t = i / (float)n;
                    float px = x + lean * t * t + (float)Math.Sin(t * Math.PI) * height * 0.05f;
                    float py = baseY - height * t;
                    float w = (5f - 2.6f * t) * scale;
                    g.DrawLine(ring, px - w, py, px + w, py - 1.5f);
                }
            float[] angles = { 195, 215, 240, 268, 300, 325, 350, 10, 165 };
            foreach (float a in angles)
            {
                double rad = a * Math.PI / 180;
                float len = height * (0.34f + 0.04f * (float)Math.Cos(rad * 3));
                var pts = new List<PointF>();
                var back = new List<PointF>();
                for (int i = 0; i <= 16; i++)
                {
                    float t = i / 16f;
                    float cx = top.X + (float)Math.Cos(rad) * len * t;
                    float cy = top.Y + (float)Math.Sin(rad) * len * t + len * 0.5f * t * t;
                    float wv = (float)Math.Sin(Math.PI * Math.Pow(t, 0.8)) * len * 0.085f;
                    // Ragged edge: the leaflets.
                    float rag = (i % 2 == 0) ? 1f : 0.55f;
                    pts.Add(new PointF(cx, cy - wv * rag));
                    back.Insert(0, new PointF(cx, cy + wv * rag));
                }
                pts.AddRange(back);
                g.FillPolygon(brush, pts.ToArray());
            }
            // Coconuts.
            using (var nut = new SolidBrush(Color.FromArgb(color.A, Math.Min(255, color.R + 30), color.G + 10, color.B + 10)))
            {
                g.FillEllipse(nut, top.X - 6 * scale, top.Y + 1, 6 * scale, 6 * scale);
                g.FillEllipse(nut, top.X + 0.5f * scale, top.Y + 3, 6 * scale, 6 * scale);
            }
        }
    }

    // An alligator lying on the shore, facing left, drawn as a pencil sketch: its outline gone over
    // three times with a little jitter, scutes along the back, an eye and teeth.
    internal static void Alligator(Graphics g, RectangleF box)
    {
        float[,] outline = {
            {0.00f,0.62f},{0.05f,0.55f},{0.14f,0.50f},{0.18f,0.40f},{0.21f,0.37f},{0.245f,0.44f},
            {0.30f,0.45f},{0.40f,0.37f},{0.52f,0.35f},{0.62f,0.40f},{0.75f,0.50f},{0.88f,0.60f},
            {1.00f,0.70f},{0.88f,0.69f},{0.75f,0.67f},{0.62f,0.71f},{0.56f,0.77f},{0.60f,0.93f},
            {0.53f,0.94f},{0.50f,0.80f},{0.38f,0.81f},{0.34f,0.95f},{0.27f,0.95f},{0.29f,0.82f},
            {0.20f,0.77f},{0.10f,0.72f},{0.02f,0.68f},
        };
        Func<float, float, PointF> at = (u, v) => new PointF(box.X + u * box.Width, box.Y + v * box.Height);
        var rnd = new Random(42);
        // A faint fill so it reads against the shore.
        var fillPts = new PointF[outline.GetLength(0)];
        for (int i = 0; i < fillPts.Length; i++) fillPts[i] = at(outline[i, 0], outline[i, 1]);
        using (var body = new SolidBrush(Color.FromArgb(70, 60, 140, 100)))
            g.FillClosedCurve(body, fillPts, FillMode.Winding, 0.4f);
        for (int pass = 0; pass < 3; pass++)
        {
            var pts = new PointF[outline.GetLength(0)];
            for (int i = 0; i < pts.Length; i++)
            {
                var p = at(outline[i, 0], outline[i, 1]);
                pts[i] = new PointF(p.X + (float)(rnd.NextDouble() - 0.5) * 2.2f, p.Y + (float)(rnd.NextDouble() - 0.5) * 2.2f);
            }
            using (var pen = new Pen(Color.FromArgb(pass == 0 ? 230 : 120, 200, 255, 220), pass == 0 ? 1.6f : 1f) { LineJoin = LineJoin.Round })
                g.DrawClosedCurve(pen, pts, 0.4f, FillMode.Winding);
        }
        using (var pen = new Pen(Color.FromArgb(200, 200, 255, 220), 1.2f))
        {
            // Scutes: little peaks along the back and tail.
            for (float u = 0.32f; u < 0.88f; u += 0.035f)
            {
                float v = u < 0.52f ? 0.45f - (u - 0.30f) * 0.45f : 0.35f + (u - 0.52f) * 0.62f;
                var a = at(u, v);
                var peak = at(u + 0.012f, v - 0.11f);
                var b = at(u + 0.024f, v + 0.01f);
                g.DrawLines(pen, new[] { a, peak, b });
            }
            // Mouth and teeth.
            g.DrawLine(pen, at(0.02f, 0.63f), at(0.19f, 0.61f));
            for (float u = 0.03f; u < 0.17f; u += 0.022f)
                g.DrawLines(pen, new[] { at(u, 0.62f), at(u + 0.006f, 0.67f), at(u + 0.012f, 0.62f) });
            // Belly scales.
            for (float u = 0.30f; u < 0.60f; u += 0.04f)
                g.DrawLine(pen, at(u, 0.70f), at(u + 0.01f, 0.79f));
        }
        // The eye.
        using (var eye = new SolidBrush(Color.FromArgb(255, 255, 220, 90)))
            g.FillEllipse(eye, at(0.200f, 0.40f).X, at(0.200f, 0.40f).Y, 4.5f, 3.5f);
    }
}

// Flat rounded buttons: the main one filled with the sunset, the other outlined.
class SunsetButton : Button
{
    public bool Primary;
    bool hover, down;

    public SunsetButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI Black", 13f, FontStyle.Italic);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(MatportLauncher.Ink);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var path = new GraphicsPath())
        {
            float d = 14;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            if (Primary)
            {
                var a = MatportLauncher.IsTest ? MatportLauncher.Teal : MatportLauncher.Pink;
                var b = MatportLauncher.Orange;
                if (hover) { a = ControlPaint.Light(a, 0.25f); b = ControlPaint.Light(b, 0.25f); }
                if (down) { a = ControlPaint.Dark(a, 0.1f); b = ControlPaint.Dark(b, 0.1f); }
                using (var fill = new LinearGradientBrush(r, a, b, 0f))
                    g.FillPath(fill, path);
                using (var edge = new Pen(Color.FromArgb(160, 255, 255, 255), 1f))
                    g.DrawPath(edge, path);
            }
            else
            {
                using (var fill = new SolidBrush(hover ? MatportLauncher.PanelHot : MatportLauncher.Panel))
                    g.FillPath(fill, path);
                using (var edge = new Pen(Color.FromArgb(180, 255, 120, 190), 1.4f))
                    g.DrawPath(edge, path);
            }
        }
        var color = Primary ? Color.FromArgb(255, 30, 8, 46) : MatportLauncher.Soft;
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
