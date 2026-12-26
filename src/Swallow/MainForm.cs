namespace Swallow;

public sealed class MainForm : Form
{
    private readonly Dictionary<string, CheckBox> _checks = new();
    private readonly TextBox _logBox;
    private readonly Button _optimizeButton;
    private readonly Button _analyzeButton;
    private readonly Button _revertButton;

    public MainForm()
    {
        Text = "Swallow - Otimização segura do Windows";
        Width = 860;
        Height = 680;
        MinimumSize = new Size(760, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(18, 18, 24);
        ForeColor = Color.FromArgb(235, 235, 240);
        Font = new Font("Segoe UI", 10F);

        var title = new Label
        {
            Text = "Swallow",
            Font = new Font("Segoe UI", 26F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(24, 16),
        };
        var subtitle = new Label
        {
            Text = "Otimização segura para jogos: limpa o descartável, ajusta o Windows e registra " +
                   "tudo para poder reverter. Não encerra suas tarefas e não toca no WSL.",
            AutoSize = false,
            Width = 790,
            Height = 36,
            Location = new Point(26, 62),
            ForeColor = Color.FromArgb(170, 170, 185),
        };
        Controls.Add(title);
        Controls.Add(subtitle);

        var optionsPanel = new FlowLayoutPanel
        {
            Location = new Point(24, 104),
            Width = 400,
            Height = 420,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Color.FromArgb(26, 26, 36),
            Padding = new Padding(12),
        };
        Controls.Add(optionsPanel);

        AddGroup(optionsPanel, "Segurança (sempre recomendado)");
        AddCheck(optionsPanel, "restore", "Ponto de restauração + backup de registro", true);
        AddGroup(optionsPanel, "Limpeza");
        AddCheck(optionsPanel, "temp", "Temporários com mais de 24 horas", true);
        AddCheck(optionsPanel, "crash", "Relatórios de erro com mais de 7 dias", true);
        AddCheck(optionsPanel, "dns", "Limpar cache DNS", true);
        AddCheck(optionsPanel, "shader", "Cache de shaders (recompila no próximo jogo)", false);
        AddCheck(optionsPanel, "recycle", "Esvaziar a Lixeira", false);
        AddCheck(optionsPanel, "wu", "Cache do Windows Update", false);
        AddGroup(optionsPanel, "Jogos e desempenho");
        AddCheck(optionsPanel, "gamemode", "Ativar o Modo de Jogo do Windows", true);
        AddCheck(optionsPanel, "dvr", "Desativar gravação em segundo plano (Game DVR)", true);
        AddCheck(optionsPanel, "gpu", "Agendamento de GPU por hardware (reiniciar)", true);
        AddCheck(optionsPanel, "power", "Plano de energia Alto desempenho", true);
        AddCheck(optionsPanel, "mouse", "Desativar aceleração do mouse", false);
        AddCheck(optionsPanel, "visual", "Efeitos visuais para desempenho", false);
        AddGroup(optionsPanel, "Avançado (opcional)");
        AddCheck(optionsPanel, "sysmain", "Desativar SysMain", false);
        AddCheck(optionsPanel, "diagtrack", "Desativar telemetria (DiagTrack)", false);

        _logBox = new TextBox
        {
            Location = new Point(440, 104),
            Width = 380,
            Height = 420,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(12, 12, 18),
            ForeColor = Color.FromArgb(200, 230, 200),
            Font = new Font("Consolas", 9F),
            BorderStyle = BorderStyle.FixedSingle,
        };
        Controls.Add(_logBox);

        _analyzeButton = MakeButton("Analisar", 24, Color.FromArgb(45, 45, 65));
        _optimizeButton = MakeButton("Otimizar agora", 190, Color.FromArgb(0, 120, 215));
        _revertButton = MakeButton("Reverter ajustes", 390, Color.FromArgb(120, 60, 40));
        Controls.Add(_analyzeButton);
        Controls.Add(_optimizeButton);
        Controls.Add(_revertButton);

        var footer = new Label
        {
            Text = "Backup, estado de reversão e log ficam em Documentos\\Swallow. " +
                   "RAM em cache não é forçada: o Windows libera sozinho quando o jogo precisa.",
            AutoSize = false,
            Width = 790,
            Height = 30,
            Location = new Point(26, 590),
            ForeColor = Color.FromArgb(150, 150, 165),
            Font = new Font("Segoe UI", 9F),
        };
        Controls.Add(footer);

        _analyzeButton.Click += async (_, _) => await RunAsync(o => o.Analyze());
        _revertButton.Click += async (_, _) =>
        {
            var confirm = MessageBox.Show(
                "Reverter os ajustes da última otimização para os valores anteriores?",
                "Swallow", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm == DialogResult.Yes)
                await RunAsync(o => o.RevertLatest());
        };
        _optimizeButton.Click += async (_, _) =>
        {
            var options = ReadOptions();
            await RunAsync(o => o.Run(options, () =>
            {
                var answer = MessageBox.Show(
                    "Não foi possível criar o ponto de restauração (o Windows permite um a cada 24 horas " +
                    "e ele pode estar desativado).\n\nContinuar mesmo assim? O backup de registro e a " +
                    "reversão continuam funcionando.",
                    "Swallow", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                return answer == DialogResult.Yes;
            }));
        };

        Log("Pronto. Clique em Analisar para ver o estado atual sem alterar nada, " +
            "ou em Otimizar agora com as opções marcadas.");
        if (!Optimizer.IsAdministrator())
            Log("Aviso: execute como administrador para ponto de restauração e ajustes do sistema.");
    }

    private void AddGroup(Control parent, string text)
    {
        parent.Controls.Add(new Label
        {
            Text = text,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(120, 190, 255),
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 4),
        });
    }

    private void AddCheck(Control parent, string key, string text, bool isChecked)
    {
        var check = new CheckBox
        {
            Text = text,
            Checked = isChecked,
            AutoSize = true,
            Margin = new Padding(4, 2, 0, 2),
        };
        _checks[key] = check;
        parent.Controls.Add(check);
    }

    private Button MakeButton(string text, int x, Color backColor)
    {
        return new Button
        {
            Text = text,
            Location = new Point(x, 540),
            Width = 180,
            Height = 40,
            BackColor = backColor,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
        };
    }

    private OptimizeOptions ReadOptions() => new()
    {
        RestorePoint = _checks["restore"].Checked,
        CleanTemp = _checks["temp"].Checked,
        CleanCrashDumps = _checks["crash"].Checked,
        FlushDns = _checks["dns"].Checked,
        CleanShaderCache = _checks["shader"].Checked,
        EmptyRecycleBin = _checks["recycle"].Checked,
        CleanWindowsUpdateCache = _checks["wu"].Checked,
        GameMode = _checks["gamemode"].Checked,
        DisableGameDvr = _checks["dvr"].Checked,
        GpuScheduling = _checks["gpu"].Checked,
        HighPerformancePower = _checks["power"].Checked,
        DisableMouseAcceleration = _checks["mouse"].Checked,
        VisualEffectsPerformance = _checks["visual"].Checked,
        DisableSysMain = _checks["sysmain"].Checked,
        DisableDiagTrack = _checks["diagtrack"].Checked,
    };

    private async Task RunAsync(Action<Optimizer> action)
    {
        SetButtonsEnabled(false);
        try
        {
            await Task.Run(() =>
            {
                var optimizer = new Optimizer(Log);
                action(optimizer);
            });
        }
        catch (Exception ex)
        {
            Log($"Erro inesperado: {ex.Message}");
        }
        finally
        {
            SetButtonsEnabled(true);
        }
    }

    private void SetButtonsEnabled(bool enabled)
    {
        if (InvokeRequired)
        {
            Invoke(() => SetButtonsEnabled(enabled));
            return;
        }
        _analyzeButton.Enabled = enabled;
        _optimizeButton.Enabled = enabled;
        _revertButton.Enabled = enabled;
    }

    private void Log(string message)
    {
        if (InvokeRequired)
        {
            Invoke(() => Log(message));
            return;
        }
        _logBox.AppendText(message + Environment.NewLine);
    }
}
