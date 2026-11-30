using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MatportLauncher;

public sealed class MainForm : Form
{
    private readonly LauncherSettings _settings = SettingsStore.Load();
    private readonly ListView _games = new();
    private readonly PictureBox _coverPreview = new();
    private readonly Label _heading = new();
    private readonly Label _subtitle = new();
    private readonly Button _launch = new();
    private readonly Button _add = new();
    private readonly Button _remove = new();
    private readonly Button _favorite = new();
    private readonly Button _edit = new();
    private readonly Button _nvidia = new();
    private readonly Button _amd = new();
    private readonly Button _runtimeFolder = new();
    private readonly ComboBox _language = new();
    private readonly Color _background = Color.FromArgb(13, 15, 29);
    private readonly Color _panel = Color.FromArgb(24, 27, 47);
    private readonly Color _pink = Color.FromArgb(255, 65, 145);
    private readonly Color _orange = Color.FromArgb(255, 142, 75);

    private bool English => _settings.Language == "en";
    private GameEntry? SelectedGame => _games.SelectedItems.Count == 0 ? null : _games.SelectedItems[0].Tag as GameEntry;

    public MainForm()
    {
        Text = "MATPORT VI | GAME HUB";
        MinimumSize = new Size(960, 640);
        Size = new Size(1180, 780);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = _background;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10F);
        BuildInterface();
        RefreshGames();
        ApplyLanguage();
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(26), BackColor = _background };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 126));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = _background };
        _heading.SetBounds(0, 0, 650, 48);
        _heading.Font = new Font("Segoe UI", 25F, FontStyle.Bold);
        _heading.ForeColor = _pink;
        _heading.Text = "MATPORT VI";
        _subtitle.SetBounds(2, 54, 700, 28);
        _subtitle.ForeColor = Color.FromArgb(180, 190, 210);
        header.Controls.Add(_heading);
        header.Controls.Add(_subtitle);
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Items.AddRange(["Português (Brasil)", "English"]);
        _language.SelectedIndex = _settings.Language == "en" ? 1 : 0;
        _language.Width = 165;
        _language.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _language.Location = new Point(Width - 260, 12);
        _language.SelectedIndexChanged += (_, _) => { _settings.Language = _language.SelectedIndex == 1 ? "en" : "pt-BR"; Save(); ApplyLanguage(); };
        header.Controls.Add(_language);
        root.Controls.Add(header, 0, 0);

        var body = new Panel { Dock = DockStyle.Fill, BackColor = _panel, Padding = new Padding(16) };
        _games.Dock = DockStyle.Fill;
        _games.View = View.Details;
        _games.FullRowSelect = true;
        _games.MultiSelect = false;
        _games.BorderStyle = BorderStyle.None;
        _games.BackColor = _panel;
        _games.ForeColor = Color.White;
        _games.Font = new Font("Segoe UI", 11F);
        _games.Columns.Add("GAME", 240);
        _games.Columns.Add("EXECUTABLE", 470);
        _games.Columns.Add("LAST PLAYED", 150);
        _games.Columns.Add("LAUNCHES", 90);
        _games.SelectedIndexChanged += (_, _) => { UpdateButtons(); UpdateCover(); };
        _games.DoubleClick += (_, _) => LaunchSelected();
        _coverPreview.Dock = DockStyle.Right;
        _coverPreview.Width = 190;
        _coverPreview.SizeMode = PictureBoxSizeMode.Zoom;
        _coverPreview.BackColor = Color.FromArgb(17, 19, 34);
        body.Controls.Add(_coverPreview);
        body.Controls.Add(_games);
        root.Controls.Add(body, 0, 1);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2, Padding = new Padding(0, 12, 0, 0), BackColor = _background };
        for (int i = 0; i < 4; i++) footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        StyleButton(_launch, "JOGAR", _pink, Color.White);
        StyleButton(_add, "+ ADICIONAR JOGO", _panel, Color.White);
        StyleButton(_edit, "EDITAR", _panel, Color.White);
        StyleButton(_favorite, "☆ FAVORITO", _panel, _orange);
        StyleButton(_remove, "REMOVER", _panel, Color.FromArgb(240, 120, 130));
        StyleButton(_nvidia, "BAIXAR NVIDIA DLSS", _panel, Color.FromArgb(140, 210, 150));
        StyleButton(_amd, "BAIXAR AMD FSR", _panel, Color.FromArgb(140, 180, 255));
        StyleButton(_runtimeFolder, "PASTA DO MATPORT", _panel, Color.FromArgb(220, 190, 255));
        _launch.Click += (_, _) => LaunchSelected();
        _add.Click += (_, _) => AddGame();
        _edit.Click += (_, _) => EditSelected();
        _remove.Click += (_, _) => RemoveSelected();
        _favorite.Click += (_, _) => ToggleFavorite();
        _nvidia.Click += (_, _) => RunDependencyScript("Get-NVIDIA-DLSS.cmd");
        _amd.Click += (_, _) => RunDependencyScript("Get-AMD-FSR.cmd");
        _runtimeFolder.Click += (_, _) => ChooseMatportRepository();
        footer.Controls.Add(_launch, 0, 0);
        footer.Controls.Add(_add, 1, 0);
        footer.Controls.Add(_edit, 2, 0);
        footer.Controls.Add(_favorite, 3, 0);
        footer.Controls.Add(_remove, 0, 1);
        footer.Controls.Add(_nvidia, 1, 1);
        footer.Controls.Add(_amd, 2, 1);
        footer.Controls.Add(_runtimeFolder, 3, 1);
        root.Controls.Add(footer, 0, 2);
    }

    private void StyleButton(Button button, string text, Color back, Color fore)
    {
        button.Text = text;
        button.Dock = DockStyle.Fill;
        button.Margin = new Padding(0, 0, 10, 8);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = back;
        button.ForeColor = fore;
        button.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        button.Cursor = Cursors.Hand;
    }

    private void ApplyLanguage()
    {
        _subtitle.Text = English ? "YOUR PC GAME LIBRARY  /  PLAY WITHOUT LIMITS" : "SUA BIBLIOTECA DE JOGOS  /  JOGUE SEM LIMITES";
        _launch.Text = English ? "PLAY" : "JOGAR";
        _add.Text = English ? "+ ADD GAME" : "+ ADICIONAR JOGO";
        _edit.Text = English ? "EDIT" : "EDITAR";
        _favorite.Text = English ? "☆ FAVORITE" : "☆ FAVORITO";
        _remove.Text = English ? "REMOVE" : "REMOVER";
        _nvidia.Text = English ? "GET NVIDIA DLSS" : "BAIXAR NVIDIA DLSS";
        _amd.Text = English ? "GET AMD FSR" : "BAIXAR AMD FSR";
        _runtimeFolder.Text = English ? "MATPORT FOLDER" : "PASTA DO MATPORT";
        _games.Columns[0].Text = English ? "GAME" : "JOGO";
        _games.Columns[1].Text = English ? "EXECUTABLE" : "EXECUTÁVEL";
        _games.Columns[2].Text = English ? "LAST PLAYED" : "ÚLTIMA VEZ";
        _games.Columns[3].Text = English ? "LAUNCHES" : "ABERTURAS";
        UpdateButtons();
    }

    private void UpdateCover()
    {
        var old = _coverPreview.Image;
        _coverPreview.Image = null;
        old?.Dispose();
        var path = SelectedGame?.CoverPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try { using var source = Image.FromFile(path); _coverPreview.Image = new Bitmap(source); }
        catch { _coverPreview.Image = null; }
    }

    private void RefreshGames()
    {
        _games.BeginUpdate();
        _games.Items.Clear();
        foreach (var game in _settings.Games.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayedUtc))
        {
            var item = new ListViewItem((game.Favorite ? "★ " : "") + game.Name) { Tag = game };
            item.SubItems.Add(game.ExecutablePath);
            item.SubItems.Add(game.LastPlayedUtc?.ToLocalTime().ToString("g") ?? (English ? "Never" : "Nunca"));
            item.SubItems.Add(game.LaunchCount.ToString());
            _games.Items.Add(item);
        }
        _games.EndUpdate();
        UpdateButtons();
    }

    private void AddGame()
    {
        using var dialog = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", Title = English ? "Select a game executable" : "Selecione o executável do jogo", CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = Path.GetFullPath(dialog.FileName);
        if (_settings.Games.Any(g => string.Equals(g.ExecutablePath, path, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, English ? "This game is already in your library." : "Este jogo já está na biblioteca.", "Matport VI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var name = Path.GetFileNameWithoutExtension(path);
        var game = new GameEntry { Name = name, ExecutablePath = path, WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory, IsMatport = name.Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase) };
        _settings.Games.Add(game);
        Save(); RefreshGames(); SelectGame(game);
        if (game.IsMatport) MessageBox.Show(this, English ? "Matport VI executable detected. Configure its game data folder and profile with Edit." : "Executável Matport VI detectado. Configure a pasta do jogo e o perfil em Editar.", "Matport VI");
    }

    private void EditSelected()
    {
        var game = SelectedGame;
        if (game == null) return;
        using var dialog = new GameEditForm(game, English);
        if (dialog.ShowDialog(this) == DialogResult.OK) { Save(); RefreshGames(); SelectGame(game); }
    }

    private void RemoveSelected()
    {
        var game = SelectedGame;
        if (game == null) return;
        var answer = MessageBox.Show(this, English ? $"Remove {game.Name} from your library? Game files will not be deleted." : $"Remover {game.Name} da biblioteca? Os arquivos do jogo não serão apagados.", "Matport VI", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        _settings.Games.Remove(game); Save(); RefreshGames();
    }

    private void ToggleFavorite()
    {
        var game = SelectedGame;
        if (game == null) return;
        game.Favorite = !game.Favorite; Save(); RefreshGames(); SelectGame(game);
    }

    private void LaunchSelected()
    {
        var game = SelectedGame;
        if (game == null) return;
        if (!File.Exists(game.ExecutablePath))
        {
            MessageBox.Show(this, English ? "Executable not found. Edit this entry and select the correct file." : "Executável não encontrado. Edite este jogo e selecione o arquivo correto.", "Matport VI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            if (game.IsMatport) LaunchMatport(game);
            else Process.Start(new ProcessStartInfo { FileName = game.ExecutablePath, Arguments = game.Arguments, WorkingDirectory = Directory.Exists(game.WorkingDirectory) ? game.WorkingDirectory : Path.GetDirectoryName(game.ExecutablePath)!, UseShellExecute = true });
            game.LastPlayedUtc = DateTime.UtcNow; game.LaunchCount++; Save(); RefreshGames(); SelectGame(game);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, English ? "Could not start game" : "Não foi possível iniciar o jogo", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void LaunchMatport(GameEntry game)
    {
        var root = FindRepositoryRoot();
        if (root == null) throw new DirectoryNotFoundException(English ? "Matport scripts were not found. Place the launcher beside the repository or configure its installation." : "Scripts do Matport não encontrados. Coloque o launcher junto ao repositório ou configure a instalação.");
        var script = Path.Combine(root, "scripts", "play-foxhound.ps1");
        if (!File.Exists(script)) throw new FileNotFoundException("scripts/play-foxhound.ps1", script);
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, WorkingDirectory = root };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(script);
        psi.ArgumentList.Add("-Exe"); psi.ArgumentList.Add(game.ExecutablePath);
        psi.ArgumentList.Add("-Build"); psi.ArgumentList.Add("release");
        // Console profile and frame generation are independent, as in the upstream script.
        psi.ArgumentList.Add(game.ConsoleProfile == "series-s" ? "-SeriesS" : "-SeriesX");
        psi.ArgumentList.Add("-Dlss");
        psi.ArgumentList.Add(game.DlssMode is "quality" or "balanced" or "performance" or "dlaa" ? game.DlssMode : "quality");
        psi.ArgumentList.Add("-FgType");
        psi.ArgumentList.Add(game.FrameGenerationType is "auto" or "dlss" or "fsr" ? game.FrameGenerationType : "auto");
        psi.ArgumentList.Add(game.FrameGeneration ? "-FrameGen" : "-NoFrameGen");
        psi.ArgumentList.Add("-FrameGenX");
        var frameMultiplier = game.FrameGenerationType == "fsr" ? 2 : Math.Clamp(game.FrameGenerationMultiplier, 2, 6);
        psi.ArgumentList.Add(frameMultiplier.ToString());
        Process.Start(psi);
    }

    private string? FindRepositoryRoot()
    {
        var candidates = new[] { _settings.MatportRepositoryPath, AppContext.BaseDirectory, Environment.CurrentDirectory };
        foreach (var start in candidates)
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; dir != null && i < 6; i++, dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "scripts", "play-foxhound.ps1"))) return dir.FullName;
        }
        return null;
    }

    private void ChooseMatportRepository()
    {
        using var dialog = new FolderBrowserDialog { Description = English ? "Select the Matport VI repository folder (containing scripts)" : "Selecione a pasta do repositório Matport VI (que contém scripts)" };
        if (Directory.Exists(_settings.MatportRepositoryPath)) dialog.SelectedPath = _settings.MatportRepositoryPath;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var selected = dialog.SelectedPath;
        if (!File.Exists(Path.Combine(selected, "scripts", "play-foxhound.ps1")))
        {
            MessageBox.Show(this, English ? "This folder does not contain scripts/play-foxhound.ps1." : "Esta pasta não contém scripts/play-foxhound.ps1.", "Matport VI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.MatportRepositoryPath = selected;
        Save();
        MessageBox.Show(this, English ? "Matport repository folder saved." : "Pasta do repositório Matport salva.", "Matport VI");
    }

    private void RunDependencyScript(string file)
    {
        var root = FindRepositoryRoot();
        if (root == null) { MessageBox.Show(this, English ? "Matport repository folder was not found." : "Pasta do repositório Matport não encontrada."); return; }
        var path = Path.Combine(root, file);
        if (!File.Exists(path)) { MessageBox.Show(this, $"Not found: {path}"); return; }
        Process.Start(new ProcessStartInfo(path) { WorkingDirectory = root, UseShellExecute = true });
    }

    private void SelectGame(GameEntry game)
    {
        foreach (ListViewItem item in _games.Items)
            if (ReferenceEquals(item.Tag, game)) { item.Selected = true; item.EnsureVisible(); break; }
    }

    private void UpdateButtons()
    {
        var game = SelectedGame;
        var enabled = game != null;
        _launch.Enabled = _remove.Enabled = _favorite.Enabled = _edit.Enabled = enabled;
        if (enabled) _favorite.Text = game!.Favorite ? (English ? "★ UNFAVORITE" : "★ DESFAVORITAR") : (English ? "☆ FAVORITE" : "☆ FAVORITO");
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
    private readonly bool _english;

    public GameEditForm(GameEntry game, bool english)
    {
        _english = english;
        Text = english ? "Game settings" : "Configurações do jogo";
        Size = new Size(760, 700); MinimumSize = new Size(700, 660); StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(20, 22, 40); ForeColor = Color.White; Font = new Font("Segoe UI", 10F);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 3, RowCount = 12 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        for (int i = 0; i < 11; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(grid);

        AddRow(grid, 0, english ? "Name" : "Nome", _name, game.Name);
        AddRow(grid, 1, "Executable", _exe, game.ExecutablePath, true);
        AddRow(grid, 2, english ? "Arguments" : "Argumentos", _args, game.Arguments);
        AddRow(grid, 3, english ? "Working folder" : "Pasta de trabalho", _working, game.WorkingDirectory, true);

        AddLabel(grid, 4, english ? "Console / resolution" : "Console / resolução");
        SetupCombo(_console, [english ? "Series X" : "Series X", english ? "Series S (720p profile)" : "Series S (perfil 720p)"]);
        _console.SelectedIndex = game.ConsoleProfile == "series-s" ? 1 : 0;
        grid.Controls.Add(_console, 1, 4); grid.SetColumnSpan(_console, 2);

        AddLabel(grid, 5, english ? "DLSS upscaling" : "Upscaling DLSS");
        SetupCombo(_dlss, ["DLAA", "Quality", "Balanced", "Performance"]);
        _dlss.SelectedIndex = game.DlssMode switch { "dlaa" => 0, "balanced" => 2, "performance" => 3, _ => 1 };
        grid.Controls.Add(_dlss, 1, 5); grid.SetColumnSpan(_dlss, 2);

        AddLabel(grid, 6, english ? "Frame generation" : "Geração de quadros");
        _frameGen.Text = english ? "Enable frame generation" : "Ativar geração de quadros";
        _frameGen.Checked = game.FrameGeneration;
        _frameGen.AutoSize = true;
        _frameGen.ForeColor = Color.White;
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
        _fgMultiplier.Width = 110; _fgMultiplier.BackColor = Color.FromArgb(35, 38, 60); _fgMultiplier.ForeColor = Color.White;
        grid.Controls.Add(_fgMultiplier, 1, 8);

        var note = new Label
        {
            Text = english
                ? "FSR 3 needs DLSS upscaling and supports 2x only. Series S changes console resolution/profile, not frame-generation availability."
                : "FSR 3 precisa do upscaling DLSS e funciona somente em 2x. Series S altera o perfil/resolução do console, não a disponibilidade da geração de quadros.",
            ForeColor = Color.FromArgb(180, 190, 210),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        grid.Controls.Add(note, 0, 9); grid.SetColumnSpan(note, 3);
        AddRow(grid, 10, english ? "Cover image" : "Imagem de capa", _coverPath, game.CoverPath, true);

        bool matport = game.IsMatport || Path.GetFileNameWithoutExtension(game.ExecutablePath).Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
        foreach (Control control in new Control[] { _console, _dlss, _frameGen, _fgType, _fgMultiplier }) control.Enabled = matport;
        if (!matport)
        {
            var hint = new Label { Text = english ? "Matport options apply only to game_scarlett_master.exe." : "As opções Matport só se aplicam ao game_scarlett_master.exe.", ForeColor = Color.FromArgb(180, 190, 210), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            grid.Controls.Add(hint, 0, 10); grid.SetColumnSpan(hint, 2);
        }

        var save = new Button { Text = english ? "Save" : "Salvar", DialogResult = DialogResult.OK, Dock = DockStyle.Right, Width = 110 };
        save.Click += (_, _) =>
        {
            game.Name = _name.Text.Trim();
            game.ExecutablePath = _exe.Text.Trim();
            game.Arguments = _args.Text;
            game.WorkingDirectory = _working.Text.Trim();
            game.CoverPath = _coverPath.Text.Trim();
            game.IsMatport = Path.GetFileNameWithoutExtension(game.ExecutablePath).Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase);
            game.ConsoleProfile = _console.SelectedIndex == 1 ? "series-s" : "series-x";
            game.DlssMode = _dlss.SelectedIndex switch { 0 => "dlaa", 2 => "balanced", 3 => "performance", _ => "quality" };
            game.FrameGeneration = _frameGen.Checked;
            game.FrameGenerationType = _fgType.SelectedIndex switch { 1 => "dlss", 2 => "fsr", _ => "auto" };
            game.FrameGenerationMultiplier = (int)_fgMultiplier.Value;
        };
        grid.Controls.Add(save, 2, 11); AcceptButton = save;
    }

    private static void AddLabel(TableLayoutPanel grid, int row, string label) =>
        grid.Controls.Add(new Label { Text = label, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, row);

    private static void SetupCombo(ComboBox combo, string[] items)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.Items.AddRange(items);
        combo.Dock = DockStyle.Fill;
        combo.BackColor = Color.FromArgb(35, 38, 60);
        combo.ForeColor = Color.White;
    }

    private void AddRow(TableLayoutPanel grid, int row, string label, TextBox box, string value, bool browse = false)
    {
        AddLabel(grid, row, label);
        box.Text = value; box.Dock = DockStyle.Fill; box.BackColor = Color.FromArgb(35, 38, 60); box.ForeColor = Color.White;
        grid.Controls.Add(box, 1, row);
        if (browse)
        {
            var button = new Button { Text = "...", Dock = DockStyle.Fill };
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
        else grid.SetColumnSpan(box, 2);
    }
}
