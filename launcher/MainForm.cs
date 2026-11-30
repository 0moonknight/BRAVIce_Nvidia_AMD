using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MatportLauncher;

public sealed class MainForm : Form
{
    private readonly LauncherSettings _settings = SettingsStore.Load();
    private readonly ListView _games = new();
    private readonly Label _heading = new();
    private readonly Label _subtitle = new();
    private readonly Button _launch = new();
    private readonly Button _add = new();
    private readonly Button _remove = new();
    private readonly Button _favorite = new();
    private readonly ComboBox _language = new();
    private readonly Color _background = Color.FromArgb(13, 15, 29);
    private readonly Color _panel = Color.FromArgb(24, 27, 47);
    private readonly Color _pink = Color.FromArgb(255, 65, 145);
    private readonly Color _orange = Color.FromArgb(255, 142, 75);

    private bool English => _settings.Language == "en";

    public MainForm()
    {
        Text = "MATPORT VI | GAME HUB";
        MinimumSize = new Size(900, 580);
        Size = new Size(1120, 720);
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
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(28), BackColor = _background };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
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
        _language.SelectedIndexChanged += (_, _) =>
        {
            _settings.Language = _language.SelectedIndex == 1 ? "en" : "pt-BR";
            Save();
            ApplyLanguage();
        };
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
        _games.Columns.Add("GAME", 260);
        _games.Columns.Add("EXECUTABLE", 490);
        _games.Columns.Add("LAST PLAYED", 150);
        _games.SelectedIndexChanged += (_, _) => UpdateButtons();
        _games.DoubleClick += (_, _) => LaunchSelected();
        body.Controls.Add(_games);
        root.Controls.Add(body, 0, 1);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 14, 0, 0), BackColor = _background };
        StyleButton(_launch, "JOGAR", _pink, Color.White, 145);
        StyleButton(_add, "+ ADICIONAR JOGO", _panel, Color.White, 175);
        StyleButton(_favorite, "☆ FAVORITO", _panel, _orange, 145);
        StyleButton(_remove, "REMOVER", _panel, Color.FromArgb(240, 120, 130), 120);
        _launch.Click += (_, _) => LaunchSelected();
        _add.Click += (_, _) => AddGame();
        _remove.Click += (_, _) => RemoveSelected();
        _favorite.Click += (_, _) => ToggleFavorite();
        footer.Controls.AddRange([_launch, _add, _favorite, _remove]);
        root.Controls.Add(footer, 0, 2);
    }

    private void StyleButton(Button button, string text, Color back, Color fore, int width)
    {
        button.Text = text;
        button.Width = width;
        button.Height = 44;
        button.Margin = new Padding(0, 0, 12, 0);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = back;
        button.ForeColor = fore;
        button.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        button.Cursor = Cursors.Hand;
    }

    private void ApplyLanguage()
    {
        _heading.Text = English ? "MATPORT VI" : "MATPORT VI";
        _subtitle.Text = English ? "YOUR PC GAME LIBRARY  /  PLAY WITHOUT LIMITS" : "SUA BIBLIOTECA DE JOGOS  /  JOGUE SEM LIMITES";
        _launch.Text = English ? "PLAY" : "JOGAR";
        _add.Text = English ? "+ ADD GAME" : "+ ADICIONAR JOGO";
        _favorite.Text = English ? "☆ FAVORITE" : "☆ FAVORITO";
        _remove.Text = English ? "REMOVE" : "REMOVER";
        _games.Columns[0].Text = English ? "GAME" : "JOGO";
        _games.Columns[1].Text = English ? "EXECUTABLE" : "EXECUTÁVEL";
        _games.Columns[2].Text = English ? "LAST PLAYED" : "ÚLTIMA VEZ";
        UpdateButtons();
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
            _games.Items.Add(item);
        }
        _games.EndUpdate();
        UpdateButtons();
    }

    private GameEntry? SelectedGame => _games.SelectedItems.Count == 0 ? null : _games.SelectedItems[0].Tag as GameEntry;

    private void AddGame()
    {
        using var dialog = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", Title = English ? "Select a game executable" : "Selecione o executável do jogo", CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var path = Path.GetFullPath(dialog.FileName);
        var existing = _settings.Games.FirstOrDefault(g => string.Equals(g.ExecutablePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            MessageBox.Show(this, English ? "This game is already in your library." : "Este jogo já está na biblioteca.", "Matport VI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var name = Path.GetFileNameWithoutExtension(path);
        var game = new GameEntry { Name = name, ExecutablePath = path, WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory, IsMatport = name.Equals("game_scarlett_master", StringComparison.OrdinalIgnoreCase) };
        _settings.Games.Add(game);
        Save();
        RefreshGames();
        SelectGame(game);
    }

    private void RemoveSelected()
    {
        var game = SelectedGame;
        if (game == null) return;
        var answer = MessageBox.Show(this, English ? $"Remove {game.Name} from your library?" : $"Remover {game.Name} da biblioteca?", "Matport VI", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        _settings.Games.Remove(game);
        Save();
        RefreshGames();
    }

    private void ToggleFavorite()
    {
        var game = SelectedGame;
        if (game == null) return;
        game.Favorite = !game.Favorite;
        Save();
        RefreshGames();
        SelectGame(game);
    }

    private void LaunchSelected()
    {
        var game = SelectedGame;
        if (game == null) return;
        if (!File.Exists(game.ExecutablePath))
        {
            MessageBox.Show(this, English ? "The executable was not found. Remove and add the game again." : "O executável não foi encontrado. Remova e adicione o jogo novamente.", "Matport VI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = game.ExecutablePath,
                Arguments = game.Arguments,
                WorkingDirectory = Directory.Exists(game.WorkingDirectory) ? game.WorkingDirectory : Path.GetDirectoryName(game.ExecutablePath)!,
                UseShellExecute = true
            };
            Process.Start(start);
            game.LastPlayedUtc = DateTime.UtcNow;
            game.LaunchCount++;
            Save();
            RefreshGames();
            SelectGame(game);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, English ? "Could not start game" : "Não foi possível iniciar o jogo", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SelectGame(GameEntry game)
    {
        foreach (ListViewItem item in _games.Items)
            if (ReferenceEquals(item.Tag, game)) { item.Selected = true; item.EnsureVisible(); break; }
    }

    private void UpdateButtons()
    {
        var hasSelection = SelectedGame != null;
        _launch.Enabled = hasSelection;
        _remove.Enabled = hasSelection;
        _favorite.Enabled = hasSelection;
        if (hasSelection) _favorite.Text = SelectedGame!.Favorite ? (English ? "★ UNFAVORITE" : "★ DESFAVORITAR") : (English ? "☆ FAVORITE" : "☆ FAVORITO");
    }

    private void Save() => SettingsStore.Save(_settings);
}
