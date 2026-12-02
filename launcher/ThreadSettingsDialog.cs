using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace MatportLauncher;

/// <summary>
/// Advanced execution controls exposed only by the tester launcher. Every option maps to an
/// environment switch read by the runtime; blank values restore the runtime/script default.
/// </summary>
internal sealed class ThreadSettingsDialog : Form
{
    private sealed record Choice(string Label, string Value)
    {
        public override string ToString() => Label;
    }

    private sealed record Setting(string Key, string Label, string[] Values, string[] Labels);

    private static readonly Setting[] Settings =
    [
        new("BRAVICE_PIPELINE_WORKERS", "Workers de criação de pipelines", ["", "1", "2", "4", "6", "8", "12", "16"], ["Automático", "1", "2", "4", "6", "8", "12", "16"]),
        new("BRAVICE_THIN_THREADS", "Threads de listas (THIN)", ["", "1", "2", "4", "6", "8", "12", "16", "24", "32"], ["Padrão", "1", "2", "4", "6", "8", "12", "16", "24", "32"]),
        new("BRAVICE_WIDE_THREADS", "Threads de refresh (WIDE)", ["", "1", "2", "4", "6", "8", "12", "16", "24", "32"], ["Padrão", "1", "2", "4", "6", "8", "12", "16", "24", "32"]),
        new("BRAVICE_LAND_THREADS", "Threads de relay / landing", ["", "1", "2", "3", "4", "6", "8", "12", "16"], ["Padrão", "1", "2", "3", "4", "6", "8", "12", "16"]),
        new("BRAVICE_MAP_THREADS", "Threads de mapeamento de páginas", ["", "1", "8"], ["Padrão", "1 (sequencial)", "8 (paralelo)"]),
        new("BRAVICE_HELPER_PRIORITY", "Prioridade das threads auxiliares", ["", "-2", "-1", "0", "1", "2"], ["Padrão", "Muito baixa (-2)", "Baixa (-1)", "Normal (0)", "Acima do normal (1)", "Alta (2)"]),
        new("BRAVICE_D3D12_BACKGROUND", "Compilação em segundo plano do driver", ["", "0", "1"], ["Padrão", "Desligada", "Ligada"]),
        new("BRAVICE_SUBMIT_FRAMES", "Frames enfileirados à frente", ["", "1", "2"], ["Padrão", "1", "2"]),
        new("BRAVICE_PIPELINE_WAIT_MS", "Espera por pipeline novo (ms)", ["", "16", "24", "50", "100", "250", "500"], ["Padrão", "16", "24", "50", "100", "250", "500"]),
        new("BRAVICE_TITLE_AFFINITY", "Afinidade das threads do jogo", ["", "ignore"], ["Padrão do jogo", "Deixar o Windows distribuir"])
    ];

    private readonly string _file;
    private readonly Dictionary<string, ComboBox> _controls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public ThreadSettingsDialog(string settingsFile)
    {
        _file = settingsFile;
        Text = "BRA VIce TEST · Thread Lab";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Color.FromArgb(17, 10, 30);
        ForeColor = Color.FromArgb(252, 246, 255);
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(660, 590);

        LoadValues();
        var heading = new Label
        {
            Text = "THREAD LAB  ·  MÉTODOS DE EXECUÇÃO",
            Left = 24, Top = 18, Width = 610, Height = 30,
            ForeColor = Color.FromArgb(255, 64, 150),
            Font = new Font("Segoe UI", 13, FontStyle.Bold),
        };
        Controls.Add(heading);
        var note = new Label
        {
            Text = "As opções são aplicadas na próxima inicialização. Use uma variável por vez nos testes A/B. “Padrão” remove a substituição e devolve o controle ao runtime.",
            Left = 26, Top = 54, Width = 608, Height = 46,
            ForeColor = Color.FromArgb(206, 190, 226),
        };
        Controls.Add(note);

        int y = 112;
        foreach (var setting in Settings)
        {
            var label = new Label
            {
                Text = setting.Label.ToUpperInvariant(),
                Left = 28, Top = y + 7, Width = 340, Height = 24,
                ForeColor = Color.FromArgb(206, 190, 226),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            };
            var combo = new ComboBox
            {
                Left = 382, Top = y, Width = 245, Height = 30,
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 18, 50),
                ForeColor = Color.FromArgb(252, 246, 255),
                Font = new Font("Segoe UI", 9.5f),
            };
            for (int i = 0; i < setting.Values.Length; i++)
                combo.Items.Add(new Choice(setting.Labels[i], setting.Values[i]));
            string current = _values.GetValueOrDefault(setting.Key, "");
            int selected = Array.FindIndex(setting.Values, v => v == current);
            combo.SelectedIndex = selected >= 0 ? selected : 0;
            _controls[setting.Key] = combo;
            Controls.Add(label);
            Controls.Add(combo);
            y += 42;
        }

        var warning = new Label
        {
            Text = "Atenção: mais threads não significam automaticamente mais FPS. Valores agressivos podem disputar CPU com o jogo, aumentar latência ou causar instabilidade. Registre os logs e compare a mesma cena.",
            Left = 28, Top = 526, Width = 605, Height = 38,
            ForeColor = Color.FromArgb(255, 174, 100),
        };
        Controls.Add(warning);

        var cancel = new Button { Text = "Cancelar", Left = 390, Top = 562, Width = 110, Height = 28, DialogResult = DialogResult.Cancel };
        var save = new Button { Text = "Salvar", Left = 516, Top = 562, Width = 110, Height = 28, DialogResult = DialogResult.OK };
        save.Click += (_, _) => SaveValues();
        Controls.Add(cancel);
        Controls.Add(save);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private void LoadValues()
    {
        if (!File.Exists(_file)) return;
        foreach (var line in File.ReadAllLines(_file))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';')) continue;
            int equals = trimmed.IndexOf('=');
            if (equals <= 0) continue;
            string key = trimmed[..equals].Trim();
            if (Settings.Any(s => s.Key == key)) _values[key] = trimmed[(equals + 1)..].Trim();
        }
    }

    private void SaveValues()
    {
        var lines = File.Exists(_file) ? File.ReadAllLines(_file).ToList() : [];
        var handled = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            int equals = trimmed.IndexOf('=');
            if (equals <= 0) continue;
            string key = trimmed[..equals].Trim();
            if (!_controls.TryGetValue(key, out var combo)) continue;
            handled.Add(key);
            string value = ((Choice)combo.SelectedItem!).Value;
            lines[i] = value.Length == 0 ? "" : key + "=" + value;
        }
        foreach (var setting in Settings)
        {
            if (handled.Contains(setting.Key)) continue;
            string value = ((Choice)_controls[setting.Key].SelectedItem!).Value;
            if (value.Length > 0) lines.Add(setting.Key + "=" + value);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllLines(_file, lines, new UTF8Encoding(false));
        MessageBox.Show(this, "Configurações salvas. Elas serão aplicadas na próxima vez que você clicar em JOGAR.", "BRA VIce TEST", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
