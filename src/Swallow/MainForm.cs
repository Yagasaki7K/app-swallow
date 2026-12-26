using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Swallow;

/// <summary>Modern dark UI: sidebar navigation, live dashboard, profile-based
/// optimization page, game session tools, benchmark and log.</summary>
public sealed class MainForm : Form
{
    private static readonly Color Bg = Color.FromArgb(11, 15, 20);
    private static readonly Color Panel = Color.FromArgb(20, 27, 36);
    private static readonly Color PanelAlt = Color.FromArgb(26, 35, 46);
    private static readonly Color Border = Color.FromArgb(42, 54, 68);
    private static readonly Color TextMain = Color.FromArgb(232, 238, 245);
    private static readonly Color TextDim = Color.FromArgb(148, 163, 178);
    private static readonly Color Accent = Color.FromArgb(34, 211, 238);
    private static readonly Color Accent2 = Color.FromArgb(167, 139, 250);
    private static readonly Color Danger = Color.FromArgb(248, 113, 113);
    private static readonly Color Ok = Color.FromArgb(52, 211, 153);

    private readonly Dictionary<string, ToggleRow> _toggles = new();
    private readonly Dictionary<string, Panel> _pages = new();
    private readonly Dictionary<string, Button> _navButtons = new();
    private readonly TextBox _logBox;
    private readonly ProgressBar _progress;
    private readonly Label _statusLabel;
    private readonly System.Windows.Forms.Timer _monitorTimer;
    private PerformanceCounter? _cpuCounter;

    // Dashboard stat labels + sparkline history
    private readonly Label _cpuValue = StatValue(), _ramValue = StatValue(),
        _diskValue = StatValue(), _procValue = StatValue();
    private readonly List<float> _cpuHistory = new();
    private readonly Panel _sparkline;

    private readonly ComboBox _gameProcessBox;
    private readonly Label _benchmarkLabel;

    public MainForm()
    {
        Text = $"Swallow v{Optimizer.Version} - Otimizador de jogos";
        Width = 1180;
        Height = 780;
        MinimumSize = new Size(1020, 660);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 10F);

        // ---------------------------------------------------------- sidebar
        var sidebar = new Panel
        {
            Dock = DockStyle.Left, Width = 220, BackColor = Color.FromArgb(14, 19, 26),
            Padding = new Padding(16),
        };
        var logo = new Label
        {
            Text = "SWALLOW",
            Font = new Font("Segoe UI", 22F, FontStyle.Bold),
            ForeColor = Accent, AutoSize = true, Location = new Point(16, 18),
        };
        var version = new Label
        {
            Text = $"v{Optimizer.Version} - otimização ousada,\nreversível e registrada",
            ForeColor = TextDim, AutoSize = true, Location = new Point(18, 56),
            Font = new Font("Segoe UI", 9F),
        };
        sidebar.Controls.Add(logo);
        sidebar.Controls.Add(version);

        var navItems = new[]
        {
            ("dashboard", "Painel ao vivo"),
            ("optimize", "Otimizar"),
            ("session", "Sessão de jogo"),
            ("benchmark", "Benchmark"),
            ("log", "Registro"),
        };
        var y = 118;
        foreach (var (key, label) in navItems)
        {
            var button = new Button
            {
                Text = "  " + label,
                Location = new Point(12, y),
                Width = 196, Height = 44,
                FlatStyle = FlatStyle.Flat,
                BackColor = Panel, ForeColor = TextMain,
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
            };
            button.FlatAppearance.BorderSize = 0;
            var pageKey = key;
            button.Click += (_, _) => ShowPage(pageKey);
            _navButtons[key] = button;
            sidebar.Controls.Add(button);
            y += 54;
        }

        _statusLabel = new Label
        {
            Text = Optimizer.IsAdministrator()
                ? "Administrador: ativo"
                : "Sem administrador:\nexecute como admin\npara efeito completo",
            ForeColor = Optimizer.IsAdministrator() ? Ok : Danger,
            AutoSize = true, Location = new Point(18, y + 16),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
        };
        sidebar.Controls.Add(_statusLabel);
        Controls.Add(sidebar);

        // ------------------------------------------------------------ pages
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(24) };
        Controls.Add(content);
        content.BringToFront();

        _logBox = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, BackColor = Color.FromArgb(8, 11, 15),
            ForeColor = Color.FromArgb(190, 242, 200), Font = new Font("Consolas", 9.5F),
            BorderStyle = BorderStyle.FixedSingle,
        };
        _progress = new ProgressBar
        {
            Dock = DockStyle.Bottom, Height = 8, Minimum = 0, Maximum = 100,
            Style = ProgressBarStyle.Continuous,
        };
        content.Controls.Add(_progress);

        _sparkline = new Panel { Height = 110, Dock = DockStyle.Fill, BackColor = Panel };
        _sparkline.Paint += PaintSparkline;
        _gameProcessBox = new ComboBox
        {
            Width = 360, DropDownStyle = ComboBoxStyle.DropDown,
            BackColor = PanelAlt, ForeColor = TextMain, Font = new Font("Segoe UI", 11F),
        };
        _benchmarkLabel = new Label
        {
            Text = "Rode antes e depois de otimizar, na mesma máquina e sem jogo aberto.\n" +
                   "É uma medição sintética de consistência, não FPS de jogo.",
            ForeColor = TextDim, AutoSize = true, Font = new Font("Segoe UI", 10.5F),
        };

        BuildDashboardPage(content);
        BuildOptimizePage(content);
        BuildSessionPage(content);
        BuildBenchmarkPage(content);
        BuildLogPage(content);
        ApplyProfile("gamer");
        ShowPage("dashboard");

        try
        {
            _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            _cpuCounter.NextValue();
        }
        catch { _cpuCounter = null; }

        _monitorTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _monitorTimer.Tick += (_, _) => UpdateDashboard();
        _monitorTimer.Start();
        UpdateDashboard();

        Log($"Swallow v{Optimizer.Version} pronto. Perfil Gamer já vem marcado na página Otimizar; " +
            "o Extremo é opt-in item a item, tudo registrado e reversível.");
        FormClosing += (_, _) =>
        {
            if (GameSession.TimerRaised) GameSession.SetTimerResolution(false);
        };
    }

    // ------------------------------------------------------------- helpers

    private static Label StatValue() => new()
    {
        Text = "-", Font = new Font("Segoe UI", 24F, FontStyle.Bold),
        ForeColor = TextMain, AutoSize = true,
    };

    private Panel NewPage(Panel parent, string key)
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = Bg, Visible = false };
        parent.Controls.Add(page);
        page.BringToFront();
        _pages[key] = page;
        return page;
    }

    private void ShowPage(string key)
    {
        foreach (var (k, page) in _pages) page.Visible = k == key;
        foreach (var (k, button) in _navButtons)
        {
            button.BackColor = k == key ? Color.FromArgb(14, 62, 78) : Panel;
            button.ForeColor = k == key ? Accent : TextMain;
        }
        if (key == "session") RefreshGameProcesses();
    }

    private static Label PageTitle(string text) => new()
    {
        Text = text, Font = new Font("Segoe UI", 20F, FontStyle.Bold),
        ForeColor = TextMain, AutoSize = true, Dock = DockStyle.Top, Height = 40,
    };

    private static Label PageSubtitle(string text) => new()
    {
        Text = text, Font = new Font("Segoe UI", 10.5F), ForeColor = TextDim,
        AutoSize = false, Dock = DockStyle.Top, Height = 34,
    };

    private Button ActionButton(string text, Color back, Color fore)
    {
        var button = new Button
        {
            Text = text, Height = 46, Width = 210, FlatStyle = FlatStyle.Flat,
            BackColor = back, ForeColor = fore, Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            Margin = new Padding(0, 0, 12, 0),
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private sealed class RoundedPanel : Panel
    {
        public RoundedPanel()
        {
            BackColor = Panel;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var path = RoundedRect(ClientRectangle, 14);
            using var pen = new Pen(Border, 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, path);
        }

        internal static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var d = radius * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d - 1, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d - 1, bounds.Bottom - d - 1, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d - 1, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>Modern switch row: label + description + pill toggle.</summary>
    private sealed class ToggleRow : Panel
    {
        private bool _checked;
        public bool Checked
        {
            get => _checked;
            set { _checked = value; Invalidate(); }
        }

        public ToggleRow(string title, string description, bool isChecked)
        {
            _checked = isChecked;
            Height = 52;
            Width = 820;
            BackColor = Panel;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            var titleLabel = new Label
            {
                Text = title, Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                ForeColor = TextMain, AutoSize = true, Location = new Point(14, 6),
            };
            var descLabel = new Label
            {
                Text = description, Font = new Font("Segoe UI", 9F),
                ForeColor = TextDim, AutoSize = true, Location = new Point(14, 28),
            };
            Controls.Add(titleLabel);
            Controls.Add(descLabel);
            foreach (Control c in Controls) c.Click += (_, _) => Checked = !Checked;
            Click += (_, _) => Checked = !Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pill = new Rectangle(Width - 76, 14, 56, 26);
            using var path = RoundedPanel.RoundedRect(pill, 13);
            using var brush = new SolidBrush(_checked ? Accent : Color.FromArgb(55, 68, 82));
            g.FillPath(brush, path);
            var knobX = _checked ? pill.Right - 24 : pill.X + 4;
            using var knob = new SolidBrush(Color.White);
            g.FillEllipse(knob, knobX, pill.Y + 4, 18, 18);
            using var borderPen = new Pen(Border);
            g.DrawLine(borderPen, 0, Height - 1, Width, Height - 1);
        }
    }

    // ----------------------------------------------------------- dashboard

    private void BuildDashboardPage(Panel parent)
    {
        var page = NewPage(parent, "dashboard");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4, BackColor = Bg,
        };
        for (var i = 0; i < 4; i++) layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 128));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(layout);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        header.Controls.Add(PageSubtitle(
            "Monitoramento ao vivo e atalhos. Otimização de verdade fica na página Otimizar, com perfil Gamer ou Extremo."));
        header.Controls.Add(PageTitle("Painel ao vivo"));
        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 4);

        layout.Controls.Add(StatCard("CPU", _cpuValue), 0, 1);
        layout.Controls.Add(StatCard("RAM em uso", _ramValue), 1, 1);
        layout.Controls.Add(StatCard("Disco do sistema livre", _diskValue), 2, 1);
        layout.Controls.Add(StatCard("Processos", _procValue), 3, 1);

        var sparkCard = new RoundedPanel { Dock = DockStyle.Fill, Margin = new Padding(6), Padding = new Padding(16) };
        var sparkTitle = new Label
        {
            Text = "CPU - últimos 60 segundos", ForeColor = TextDim,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold), Dock = DockStyle.Top, Height = 24,
        };
        sparkCard.Controls.Add(_sparkline);
        sparkCard.Controls.Add(sparkTitle);
        layout.Controls.Add(sparkCard, 0, 2);
        layout.SetColumnSpan(sparkCard, 4);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(6, 14, 6, 6) };
        var analyze = ActionButton("Analisar máquina", PanelAlt, Accent);
        analyze.Click += async (_, _) => { ShowPage("log"); await RunOptimizerAsync(o => o.Analyze()); };
        var goOptimize = ActionButton("Ir para Otimizar", Accent, Color.FromArgb(4, 32, 40));
        goOptimize.Click += (_, _) => ShowPage("optimize");
        var revert = ActionButton("Reverter última otimização", Color.FromArgb(80, 36, 36), Danger);
        revert.Width = 280;
        revert.Click += async (_, _) => await ConfirmRevertAsync();
        actions.Controls.Add(analyze);
        actions.Controls.Add(goOptimize);
        actions.Controls.Add(revert);
        layout.Controls.Add(actions, 0, 3);
        layout.SetColumnSpan(actions, 4);
    }

    private RoundedPanel StatCard(string title, Label value)
    {
        var card = new RoundedPanel { Dock = DockStyle.Fill, Margin = new Padding(6), Padding = new Padding(16) };
        var titleLabel = new Label
        {
            Text = title.ToUpperInvariant(), ForeColor = TextDim,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold), AutoSize = true,
            Location = new Point(16, 14),
        };
        value.Location = new Point(16, 40);
        card.Controls.Add(titleLabel);
        card.Controls.Add(value);
        return card;
    }

    private void UpdateDashboard()
    {
        try
        {
            float cpu = 0;
            if (_cpuCounter is not null) cpu = _cpuCounter.NextValue();
            _cpuValue.Text = $"{cpu:0}%";
            _cpuHistory.Add(cpu);
            if (_cpuHistory.Count > 60) _cpuHistory.RemoveAt(0);
            _sparkline.Invalidate();

            var (total, available, load) = Optimizer.MemoryInfo();
            _ramValue.Text = total > 0 ? $"{load}%" : "-";
            _ramValue.ForeColor = load > 85 ? Danger : TextMain;

            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            _diskValue.Text = Optimizer.FormatBytes(drive.AvailableFreeSpace);
            _procValue.Text = Process.GetProcesses().Length.ToString();
            _ = available;
        }
        catch { /* dashboard is best effort */ }
    }

    private void PaintSparkline(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_cpuHistory.Count < 2) return;
        var w = _sparkline.Width;
        var h = _sparkline.Height;
        using var gridPen = new Pen(Color.FromArgb(35, 46, 58));
        for (var i = 1; i < 4; i++) g.DrawLine(gridPen, 0, h * i / 4, w, h * i / 4);
        var points = _cpuHistory.Select((v, i) => new PointF(
            (float)i / 59 * w, h - Math.Clamp(v, 0, 100) / 100f * (h - 8) - 4)).ToArray();
        using var linePen = new Pen(Accent, 2.5f);
        g.DrawLines(linePen, points);
    }

    // ------------------------------------------------------------ optimize

    private void BuildOptimizePage(Panel parent)
    {
        var page = NewPage(parent, "optimize");
        var header = new Panel { Dock = DockStyle.Top, Height = 118, BackColor = Bg };
        header.Controls.Add(PageSubtitle(
            "Perfil Gamer é o padrão ousado e reversível. Extremo liga itens agressivos - leia cada descrição antes."));
        header.Controls.Add(PageTitle("Otimizar"));

        var profiles = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 52, BackColor = Bg,
        };
        var essential = ActionButton("Essencial", PanelAlt, TextMain);
        var gamer = ActionButton("Gamer (recomendado)", Accent, Color.FromArgb(4, 32, 40));
        var extreme = ActionButton("Extremo", Color.FromArgb(80, 36, 36), Danger);
        essential.Click += (_, _) => ApplyProfile("essential");
        gamer.Click += (_, _) => ApplyProfile("gamer");
        extreme.Click += (_, _) => ApplyProfile("extreme");
        profiles.Controls.Add(essential);
        profiles.Controls.Add(gamer);
        profiles.Controls.Add(extreme);
        header.Controls.Add(profiles);
        page.Controls.Add(header);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 64, BackColor = Bg, Padding = new Padding(0, 10, 0, 0) };
        var run = ActionButton("Otimizar agora", Accent, Color.FromArgb(4, 32, 40));
        run.Width = 250;
        run.Click += async (_, _) =>
        {
            ShowPage("log");
            var options = ReadOptions();
            await RunOptimizerAsync(o => o.Run(options, () =>
            {
                var answer = MessageBox.Show(
                    "Não foi possível criar o ponto de restauração (limite de um a cada 24 horas, ou desativado).\n\n" +
                    "Continuar mesmo assim? Backup de registro e reversão continuam funcionando.",
                    "Swallow", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                return answer == DialogResult.Yes;
            }));
        };
        var revert = ActionButton("Reverter ajustes", Color.FromArgb(80, 36, 36), Danger);
        revert.Click += async (_, _) => await ConfirmRevertAsync();
        footer.Controls.Add(run);
        footer.Controls.Add(revert);
        page.Controls.Add(footer);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Bg };
        var list = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, BackColor = Bg, Width = 860,
        };
        scroll.Controls.Add(list);
        page.Controls.Add(scroll);
        scroll.BringToFront();

        void Group(string title)
        {
            list.Controls.Add(new Label
            {
                Text = title.ToUpperInvariant(), ForeColor = Accent2,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                AutoSize = true, Margin = new Padding(2, 18, 0, 8),
            });
        }

        void Toggle(string key, string title, string description, bool isChecked)
        {
            var row = new ToggleRow(title, description, isChecked);
            _toggles[key] = row;
            list.Controls.Add(row);
        }

        Group("Segurança");
        Toggle("restore", "Ponto de restauração + backup completo",
            "Registro, serviços, tarefas, DNS e energia registrados antes de mudar. Reversão em um clique.", true);

        Group("Núcleo gamer");
        Toggle("gamemode", "Modo de Jogo do Windows", "Prioriza o jogo e segura atualizações em segundo plano.", true);
        Toggle("dvr", "Desativar gravação em segundo plano (Game DVR)", "Para de gravar clipes sozinho; libera CPU/GPU.", true);
        Toggle("fse", "Fullscreen exclusivo clássico", "Desativa otimizações de tela cheia globalmente; menos latência de composição.", true);
        Toggle("hags", "Agendamento de GPU por hardware (HAGS)", "GPU agenda o próprio trabalho; vale após reiniciar.", true);
        Toggle("mmcss", "Prioridade MMCSS para jogos", "CPU/GPU em prioridade alta, sem reserva de 20% e sem throttling de rede.", true);
        Toggle("power", "Plano Desempenho Máximo", "Ultimate Performance oculto do Windows; em notebook gasta mais bateria.", true);
        Toggle("parking", "Desativar core parking", "Núcleos sempre acordados e piso de CPU em 100% na tomada.", true);
        Toggle("mouse", "Desativar aceleração do mouse", "Mira 1:1, sem curva do Windows.", false);
        Toggle("visual", "Efeitos visuais para desempenho", "Menus instantâneos e menos efeito decorativo.", false);
        Toggle("transparency", "Sem transparência nem animações", "Menos trabalho do compositor (DWM) o tempo todo.", false);
        Toggle("startupdelay", "Sem atraso de inicialização", "Remove os 10 segundos artificiais dos apps de startup.", true);
        Toggle("ads", "Desativar sugestões e anúncios do sistema", "Menu Iniciar, tela de bloqueio e apps silenciosos limpos.", true);
        Toggle("bgapps", "Desativar apps em segundo plano", "Apps da Store param de rodar escondidos.", false);

        Group("Limpeza profunda");
        Toggle("temp", "Temporários com mais de 24 horas", "Arquivos travados são pulados, nunca forçados.", true);
        Toggle("crash", "Relatórios de erro antigos", "Mais de 7 dias de dumps e fila do WER.", true);
        Toggle("dnsflush", "Limpar cache DNS", "Resolve nomes do zero na próxima conexão.", true);
        Toggle("shader", "Cache de shaders", "Limpa NVIDIA/AMD/Intel/D3D; primeira partida recompila e pode engasgar.", false);
        Toggle("thumb", "Cache de miniaturas e ícones", "Explorer reconstrói limpo.", false);
        Toggle("recycle", "Esvaziar a Lixeira", "Definitivo para o que estiver lá.", false);
        Toggle("wu", "Cache do Windows Update", "Pausa e retoma os serviços; libera downloads antigos.", false);
        Toggle("dism", "Limpeza de componentes (DISM)", "Remove atualizações antigas do WinSxS; pode levar minutos.", false);
        Toggle("trim", "TRIM do SSD do sistema", "ReTrim no disco do Windows.", false);

        Group("Rede e latência - opt-in");
        Toggle("nagle", "Desativar algoritmo de Nagle", "Pacotes pequenos sem espera; bom para jogo online, vale após reiniciar.", false);
        Toggle("netstack", "Ajustar pilha TCP", "Autotuning normal, RSS ligado, ECN desligado.", false);
        Toggle("cfdns", "DNS Cloudflare (1.1.1.1)", "Troca o DNS dos adaptadores ativos; anterior fica registrado para reverter.", false);

        Group("Extremo - opt-in, leia antes");
        Toggle("sysmain", "Desativar SysMain", "Pré-carregamento de apps; em SSD costuma só consumir disco/CPU.", false);
        Toggle("diagtrack", "Desativar telemetria (DiagTrack)", "Para o serviço de diagnóstico conectado.", false);
        Toggle("extrasvc", "Desativar serviços extras", "WSearch (busca), MapsBroker, RetailDemo, Fax e RemoteRegistry.", false);
        Toggle("xboxsvc", "Desativar serviços Xbox", "Pode quebrar Game Pass e salvamento em nuvem do Xbox.", false);
        Toggle("tasks", "Desativar tarefas de telemetria", "Appraiser, CEIP, DiskDiagnostic, Maps e feedback.", false);
        Toggle("msi", "GPU em modo MSI", "Interrupções por mensagem; vale após reiniciar, reverta se o vídeo instabilizar.", false);
        Toggle("bloat", "Remover apps pré-instalados", "Notícias, Clima, Clipchamp, Spotify, Candy Crush etc. Reinstalável pela Store.", false);
        Toggle("standby", "Limpar standby list ao final", "Use antes de abrir o jogo, nunca durante: libera RAM em cache para o jogo.", false);
    }

    private void ApplyProfile(string profile)
    {
        var essential = new HashSet<string>
        {
            "restore", "temp", "crash", "dnsflush", "gamemode", "dvr",
        };
        var gamer = new HashSet<string>(essential)
        {
            "fse", "hags", "mmcss", "power", "parking", "mouse", "visual",
            "transparency", "startupdelay", "ads", "bgapps", "thumb", "trim",
            "nagle", "netstack",
        };
        var extreme = new HashSet<string>(gamer)
        {
            "shader", "wu", "dism", "cfdns", "sysmain", "diagtrack",
            "extrasvc", "tasks", "msi", "standby",
            // xboxsvc, bloat and recycle stay manual even in Extreme:
            // they break Game Pass, remove apps and delete files for good.
        };
        var set = profile switch
        {
            "essential" => essential,
            "extreme" => extreme,
            _ => gamer,
        };
        foreach (var (key, row) in _toggles) row.Checked = set.Contains(key);
        Log($"Perfil aplicado: {profile}. Xbox, remoção de apps e Lixeira continuam manuais até no Extremo.");
    }

    private OptimizeOptions ReadOptions()
    {
        bool T(string key) => _toggles.TryGetValue(key, out var row) && row.Checked;
        return new OptimizeOptions
        {
            RestorePoint = T("restore"),
            CleanTemp = T("temp"), CleanCrashDumps = T("crash"), FlushDns = T("dnsflush"),
            CleanShaderCache = T("shader"), EmptyRecycleBin = T("recycle"),
            CleanWindowsUpdateCache = T("wu"), CleanThumbnailCache = T("thumb"),
            ComponentCleanup = T("dism"), SsdRetrim = T("trim"),
            GameMode = T("gamemode"), DisableGameDvr = T("dvr"),
            FullscreenOptimizationsOff = T("fse"), GpuScheduling = T("hags"),
            MmcssGaming = T("mmcss"), UltimatePerformancePower = T("power"),
            DisableCoreParking = T("parking"), DisableMouseAcceleration = T("mouse"),
            VisualEffectsPerformance = T("visual"),
            DisableTransparencyAnimations = T("transparency"),
            StartupDelayOff = T("startupdelay"), DisableSuggestionsAds = T("ads"),
            DisableBackgroundApps = T("bgapps"),
            DisableNagle = T("nagle"), NetworkStackTune = T("netstack"),
            CloudflareDns = T("cfdns"),
            DisableSysMain = T("sysmain"), DisableDiagTrack = T("diagtrack"),
            DisableExtraServices = T("extrasvc"), DisableXboxServices = T("xboxsvc"),
            DisableTelemetryTasks = T("tasks"), GpuMsiMode = T("msi"),
            RemoveBloatApps = T("bloat"), PurgeStandbyBeforeGame = T("standby"),
        };
    }

    // ------------------------------------------------------------- session

    private void BuildSessionPage(Panel parent)
    {
        var page = NewPage(parent, "session");
        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Bg };
        header.Controls.Add(PageSubtitle(
            "Ferramentas ao vivo, só enquanto o Swallow estiver aberto. Nada aqui fica gravado no sistema."));
        header.Controls.Add(PageTitle("Sessão de jogo"));
        page.Controls.Add(header);

        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, BackColor = Bg, Padding = new Padding(4, 10, 4, 4),
        };
        page.Controls.Add(body);
        body.BringToFront();

        body.Controls.Add(SectionLabel("Priorizar o jogo aberto"));
        var row = new FlowLayoutPanel { AutoSize = true, BackColor = Bg };
        row.Controls.Add(_gameProcessBox);
        var refresh = ActionButton("Atualizar lista", PanelAlt, TextMain);
        refresh.Width = 170;
        refresh.Click += (_, _) => RefreshGameProcesses();
        var prioritize = ActionButton("Prioridade Alta", Accent, Color.FromArgb(4, 32, 40));
        prioritize.Click += (_, _) =>
            Log(GameSession.Prioritize(_gameProcessBox.Text));
        row.Controls.Add(refresh);
        row.Controls.Add(prioritize);
        body.Controls.Add(row);
        body.Controls.Add(HintLabel(
            "Eleva o processo do jogo para prioridade Alta com todos os núcleos. Vale até o jogo fechar."));

        body.Controls.Add(SectionLabel("Timer resolution 0,5 ms"));
        var timerButton = ActionButton("Ativar timer 0,5 ms", PanelAlt, Accent);
        timerButton.Width = 260;
        timerButton.Click += (_, _) =>
        {
            var turnOn = !GameSession.TimerRaised;
            var ok = GameSession.SetTimerResolution(turnOn);
            timerButton.Text = GameSession.TimerRaised
                ? "Desativar timer 0,5 ms" : "Ativar timer 0,5 ms";
            Log(ok
                ? turnOn
                    ? "Timer resolution em 0,5 ms enquanto o Swallow estiver aberto (menos jitter de frame)."
                    : "Timer resolution restaurado ao padrão do Windows."
                : "O Windows recusou o ajuste de timer resolution.");
        };
        body.Controls.Add(timerButton);
        body.Controls.Add(HintLabel(
            "Reduz a granularidade do relógio do Windows de 15,6 ms para 0,5 ms. Custa um pouco de bateria em notebook."));

        body.Controls.Add(SectionLabel("RAM limpa antes de jogar"));
        var standby = ActionButton("Limpar standby list", PanelAlt, Accent);
        standby.Width = 260;
        standby.Click += async (_, _) => await RunOptimizerAsync(o => o.PurgeStandbyList());
        body.Controls.Add(standby);
        body.Controls.Add(HintLabel(
            "Libera a memória em cache para o jogo ocupar RAM limpa. Use antes de abrir o jogo, nunca durante a partida."));
    }

    private static Label SectionLabel(string text) => new()
    {
        Text = text, Font = new Font("Segoe UI", 13F, FontStyle.Bold),
        ForeColor = TextMain, AutoSize = true, Margin = new Padding(0, 22, 0, 10),
    };

    private static Label HintLabel(string text) => new()
    {
        Text = text, Font = new Font("Segoe UI", 9.5F), ForeColor = TextDim,
        AutoSize = true, Margin = new Padding(0, 6, 0, 4),
    };

    private void RefreshGameProcesses()
    {
        var current = _gameProcessBox.Text;
        _gameProcessBox.Items.Clear();
        foreach (var name in GameSession.RunningWindowProcesses())
            _gameProcessBox.Items.Add(name);
        _gameProcessBox.Text = current;
    }

    // ----------------------------------------------------------- benchmark

    private void BuildBenchmarkPage(Panel parent)
    {
        var page = NewPage(parent, "benchmark");
        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Bg };
        header.Controls.Add(PageSubtitle(
            "CPU, memória e disco em cerca de 20 segundos, com histórico para comparar antes e depois."));
        header.Controls.Add(PageTitle("Benchmark"));
        page.Controls.Add(header);

        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, BackColor = Bg, Padding = new Padding(4, 10, 4, 4),
        };
        page.Controls.Add(body);
        body.BringToFront();

        body.Controls.Add(_benchmarkLabel);
        var run = ActionButton("Rodar benchmark", Accent, Color.FromArgb(4, 32, 40));
        run.Width = 260;
        run.Margin = new Padding(0, 18, 0, 12);
        run.Click += async (_, _) =>
        {
            ShowPage("log");
            await Task.Run(() =>
            {
                var result = Benchmark.Run(Log);
                if (InvokeRequired)
                    Invoke(() => _benchmarkLabel.Text =
                        $"Última pontuação: {result.Score:0} em {result.At:dd/MM/yyyy HH:mm}\n" +
                        $"CPU 1 núcleo {result.CpuSingle:0} MB/s - todos os núcleos {result.CpuMulti:0} MB/s - " +
                        $"memória {result.MemoryCopyGBs:0.0} GB/s\n" +
                        $"Disco: escrita {result.DiskWriteMBs:0} MB/s, leitura {result.DiskReadMBs:0} MB/s. " +
                        "Compare só com esta máquina.");
            });
        };
        body.Controls.Add(run);

        var history = Benchmark.LoadHistory();
        if (history.Count > 0)
        {
            var last = history[^1];
            _benchmarkLabel.Text =
                $"Última pontuação: {last.Score:0} em {last.At:dd/MM/yyyy HH:mm} " +
                $"({history.Count} medição(ões) no histórico).\n" +
                "Rode de novo depois de otimizar e reiniciar para comparar.";
        }
    }

    // ----------------------------------------------------------------- log

    private void BuildLogPage(Panel parent)
    {
        var page = NewPage(parent, "log");
        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Bg };
        header.Controls.Add(PageSubtitle(
            "Tudo que o Swallow fez, na ordem. O arquivo completo fica em Documentos\\Swallow\\logs."));
        header.Controls.Add(PageTitle("Registro"));
        page.Controls.Add(header);
        page.Controls.Add(_logBox);
        _logBox.BringToFront();
    }

    // -------------------------------------------------------------- running

    private async Task ConfirmRevertAsync()
    {
        var confirm = MessageBox.Show(
            "Reverter os ajustes da última otimização para os valores anteriores?",
            "Swallow", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;
        ShowPage("log");
        await RunOptimizerAsync(o => o.RevertLatest());
    }

    private async Task RunOptimizerAsync(Action<Optimizer> action)
    {
        SetProgress(0);
        try
        {
            await Task.Run(() =>
            {
                var optimizer = new Optimizer(Log, SetProgress);
                action(optimizer);
            });
        }
        catch (Exception ex)
        {
            Log($"Erro inesperado: {ex.Message}");
        }
    }

    private void SetProgress(int percent)
    {
        if (InvokeRequired)
        {
            Invoke(() => SetProgress(percent));
            return;
        }
        _progress.Value = Math.Clamp(percent, 0, 100);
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
