using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Swallow;

/// <summary>Options selected in the UI, grouped by profile in MainForm.</summary>
public sealed class OptimizeOptions
{
    // Safety
    public bool RestorePoint { get; set; } = true;

    // Cleanup
    public bool CleanTemp { get; set; } = true;
    public bool CleanCrashDumps { get; set; } = true;
    public bool FlushDns { get; set; } = true;
    public bool CleanShaderCache { get; set; }
    public bool EmptyRecycleBin { get; set; }
    public bool CleanWindowsUpdateCache { get; set; }
    public bool CleanThumbnailCache { get; set; }
    public bool ComponentCleanup { get; set; }
    public bool SsdRetrim { get; set; }

    // Gaming core
    public bool GameMode { get; set; } = true;
    public bool DisableGameDvr { get; set; } = true;
    public bool GpuScheduling { get; set; } = true;
    public bool UltimatePerformancePower { get; set; } = true;
    public bool DisableCoreParking { get; set; } = true;
    public bool MmcssGaming { get; set; } = true;
    public bool FullscreenOptimizationsOff { get; set; } = true;
    public bool DisableMouseAcceleration { get; set; }
    public bool VisualEffectsPerformance { get; set; }
    public bool DisableTransparencyAnimations { get; set; }
    public bool StartupDelayOff { get; set; } = true;
    public bool DisableSuggestionsAds { get; set; } = true;
    public bool DisableBackgroundApps { get; set; }

    // Network / latency (opt-in)
    public bool DisableNagle { get; set; }
    public bool CloudflareDns { get; set; }
    public bool NetworkStackTune { get; set; }

    // Deep / aggressive (opt-in, each one is recorded and revertible,
    // except app removal, which is reinstallable from the Microsoft Store)
    public bool DisableSysMain { get; set; }
    public bool DisableDiagTrack { get; set; }
    public bool DisableExtraServices { get; set; }
    public bool DisableXboxServices { get; set; }
    public bool DisableTelemetryTasks { get; set; }
    public bool GpuMsiMode { get; set; }
    public bool RemoveBloatApps { get; set; }
    public bool PurgeStandbyBeforeGame { get; set; }
}

/// <summary>Everything needed to undo one optimization run.</summary>
public sealed class BackupState
{
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string? PreviousPowerScheme { get; set; }
    public string? CreatedPowerScheme { get; set; }
    public List<RegistryBackup> Registry { get; set; } = new();
    public List<ServiceBackup> Services { get; set; } = new();
    public List<TaskBackup> Tasks { get; set; } = new();
    public List<DnsBackup> Dns { get; set; } = new();
    public List<PowerSettingBackup> PowerSettings { get; set; } = new();
    public List<string> RemovedApps { get; set; } = new();
}

public sealed class RegistryBackup
{
    public string Hive { get; set; } = "";
    public string KeyPath { get; set; } = "";
    public string ValueName { get; set; } = "";
    public bool Existed { get; set; }
    public string? Kind { get; set; }
    public string? Value { get; set; }
}

public sealed class ServiceBackup
{
    public string Name { get; set; } = "";
    public string StartType { get; set; } = "";
    public bool WasRunning { get; set; }
}

public sealed class TaskBackup
{
    public string Path { get; set; } = "";
    public bool WasEnabled { get; set; }
}

public sealed class DnsBackup
{
    public string InterfaceAlias { get; set; } = "";
    public List<string> Servers { get; set; } = new();
}

public sealed class PowerSettingBackup
{
    public string SubGroup { get; set; } = "";
    public string Setting { get; set; } = "";
    public int AcValue { get; set; }
    public int DcValue { get; set; }
}

/// <summary>
/// Bold but reversible Windows optimizations for gaming (v0.2).
///
/// Rules that did not change:
/// - Never kills user processes, never touches WSL/Docker/virtual disks,
///   never disables security features (Defender, firewall, UAC stay on).
/// - Every registry value, service, scheduled task, DNS server and power
///   setting is recorded before it changes; Revert restores the last run.
/// - Aggressive items are opt-in in the UI and labelled with their trade-off.
/// The one exception to automatic revert is bloat-app removal: those apps
/// come back from the Microsoft Store, and the removed list is logged.
/// </summary>
public sealed class Optimizer
{
    public const string Version = "0.2";

    private readonly Action<string> _log;
    private readonly Action<int>? _progress;
    private readonly BackupState _state = new();
    private readonly HashSet<string> _recorded = new(StringComparer.OrdinalIgnoreCase);

    public string BackupDirectory { get; }
    public string LogFile { get; }

    public Optimizer(Action<string> log, Action<int>? progress = null)
    {
        _log = log;
        _progress = progress;
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Swallow");
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        BackupDirectory = Path.Combine(root, "backups", stamp);
        Directory.CreateDirectory(BackupDirectory);
        var logDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(logDir);
        LogFile = Path.Combine(logDir, $"swallow-{stamp}.log");
    }

    private void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _log(line);
        try { File.AppendAllText(LogFile, line + Environment.NewLine, Encoding.UTF8); }
        catch { /* logging must never break the run */ }
    }

    private void Progress(int percent) => _progress?.Invoke(Math.Clamp(percent, 0, 100));

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // ------------------------------------------------------------------ run

    /// <returns>false when the restore point failed and the user chose to abort.</returns>
    public bool Run(OptimizeOptions o, Func<bool> continueWithoutRestorePoint)
    {
        Progress(2);
        Log($"Swallow v{Version} - iniciando otimização.");
        if (!IsAdministrator())
            Log("Aviso: sem privilégios de administrador; ajustes do sistema vão falhar. " +
                "Feche e execute como administrador para o efeito completo.");

        if (o.RestorePoint && !CreateRestorePoint())
        {
            if (!continueWithoutRestorePoint())
            {
                Log("Cancelado pelo usuário: ponto de restauração não foi criado.");
                Progress(0);
                return false;
            }
            Log("Continuando sem ponto de restauração, por escolha do usuário. " +
                "O backup de registro e a reversão continuam funcionando.");
        }
        Progress(12);
        ExportRegistryKeys();

        // Cleanup
        if (o.CleanTemp) CleanTempFiles();
        if (o.CleanCrashDumps) CleanCrashDumps();
        if (o.CleanShaderCache) CleanShaderCache();
        if (o.CleanThumbnailCache) CleanThumbnailCache();
        if (o.CleanWindowsUpdateCache) CleanWindowsUpdateCache();
        if (o.EmptyRecycleBin) EmptyRecycleBin();
        if (o.FlushDns) RunTool("ipconfig.exe", "/flushdns", "Cache DNS limpo.");
        Progress(30);

        // Gaming core
        if (o.GameMode)
        {
            SetRegistry(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1);
            SetRegistry(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1);
            Log("Modo de Jogo do Windows ativado.");
        }
        if (o.DisableGameDvr)
        {
            SetRegistry(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0);
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
            Log("Gravação em segundo plano (Game DVR) desativada.");
        }
        if (o.FullscreenOptimizationsOff)
        {
            // Global fullscreen-optimizations off: classic exclusive fullscreen
            // path, which still removes a frame of composition latency in
            // older/DX11 titles. Per-game setting can override it back.
            SetRegistry(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2);
            SetRegistry(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1);
            SetRegistry(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 1);
            Log("Otimizações de tela cheia desativadas globalmente (fullscreen exclusivo clássico).");
        }
        if (o.GpuScheduling)
        {
            SetRegistry(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2);
            Log("Agendamento de GPU acelerado por hardware (HAGS) ativado - vale após reiniciar.");
        }
        if (o.MmcssGaming) ApplyMmcssGaming();
        Progress(45);

        if (o.UltimatePerformancePower) SetUltimatePerformancePower();
        if (o.DisableCoreParking) DisableCoreParking();
        Progress(55);

        if (o.DisableMouseAcceleration)
        {
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "0");
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "0");
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "0");
            Log("Aceleração do mouse desativada (vale após sair e entrar na conta).");
        }
        if (o.VisualEffectsPerformance)
        {
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2);
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "0");
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MouseHoverTime", "0");
            Log("Efeitos visuais ajustados para desempenho.");
        }
        if (o.DisableTransparencyAnimations)
        {
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0);
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0);
            Log("Transparência e animações de janela/barra desativadas (menos trabalho do DWM).");
        }
        if (o.StartupDelayOff)
        {
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0);
            Log("Atraso artificial de inicialização removido.");
        }
        if (o.DisableSuggestionsAds) DisableSuggestionsAds();
        if (o.DisableBackgroundApps)
        {
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1);
            Log("Apps em segundo plano desativados para este usuário.");
        }
        Progress(68);

        // Network
        if (o.DisableNagle) DisableNagle();
        if (o.NetworkStackTune) TuneNetworkStack();
        if (o.CloudflareDns) SetCloudflareDns();
        Progress(78);

        // Deep
        if (o.DisableSysMain) DisableService("SysMain", "SysMain desativado.");
        if (o.DisableDiagTrack) DisableService("DiagTrack", "DiagTrack (telemetria) desativado.");
        if (o.DisableExtraServices)
            foreach (var s in new[] { "WSearch", "MapsBroker", "RetailDemo", "Fax", "RemoteRegistry" })
                DisableService(s, $"Serviço {s} desativado.");
        if (o.DisableXboxServices)
            foreach (var s in new[] { "XblGameSave", "XboxNetApiSvc", "XboxGipSvc" })
                DisableService(s, $"Serviço Xbox {s} desativado (Game Pass pode precisar dele).");
        if (o.DisableTelemetryTasks) DisableTelemetryTasks();
        if (o.GpuMsiMode) EnableGpuMsiMode();
        Progress(88);

        if (o.RemoveBloatApps) RemoveBloatApps();
        if (o.ComponentCleanup) ComponentCleanup();
        if (o.SsdRetrim) SsdRetrim();
        if (o.PurgeStandbyBeforeGame) PurgeStandbyList();

        SaveState();
        Progress(100);
        Log($"Concluído. Backup e estado de reversão em: {BackupDirectory}");
        Log("Reinicie o computador para HAGS, MSI e serviços valerem por completo.");
        return true;
    }

    // ------------------------------------------------------------- analysis

    public void Analyze()
    {
        Log("--- Análise (nada é alterado) ---");
        var (totalRam, availRam, load) = MemoryInfo();
        Log($"RAM: {FormatBytes(availRam)} livres de {FormatBytes(totalRam)} ({load}% em uso).");
        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        try
        {
            var drive = new DriveInfo(systemDrive);
            Log($"Disco do sistema ({systemDrive}): {FormatBytes(drive.AvailableFreeSpace)} livres " +
                $"de {FormatBytes(drive.TotalSize)}.");
        }
        catch (Exception ex) { Log($"Disco do sistema: não foi possível ler ({ex.Message})."); }

        long tempBytes = 0;
        foreach (var dir in TempDirectories())
            tempBytes += MeasureDirectory(dir, TimeSpan.FromHours(24));
        Log($"Temporários com mais de 24h prontos para limpeza: {FormatBytes(tempBytes)}.");
        Log($"Plano de energia atual: {GetActivePowerScheme() ?? "desconhecido"}");
        Log($"Programas iniciando com o Windows: {CountStartupPrograms()} entradas " +
            "(Configurações > Aplicativos > Inicialização).");

        var (_, hw) = RunProcess("powershell.exe",
            "-NoProfile -Command \"Get-CimInstance Win32_Processor | Select-Object -ExpandProperty Name; " +
            "Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name; " +
            "Get-CimInstance Win32_PhysicalMemory | ForEach-Object { \\\"RAM $($_.Capacity/1GB)GB @ $($_.Speed)MHz\\\" }\"",
            60_000);
        foreach (var line in hw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Log($"Hardware: {line.Trim()}");

        using (var key = Registry.LocalMachine.OpenSubKey(
                   @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
            Log($"HAGS (HwSchMode): {key?.GetValue("HwSchMode") ?? "padrão do driver"} (2 = ativado).");

        var overlays = new[] { "Discord", "Steam", "NVIDIA Overlay", "nvcontainer", "RadeonSoftware",
            "MSIAfterburner", "RTSS", "Overwolf", "Medal", "obs64" };
        var running = Process.GetProcesses().Select(p => SafeProcessName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = overlays.Where(running.Contains).ToList();
        Log(found.Count > 0
            ? $"Overlays/captura rodando agora: {string.Join(", ", found)}. Cada overlay custa CPU/GPU e pode causar stutter; feche os que não usa ao jogar."
            : "Nenhum overlay conhecido rodando agora.");

        var top = Process.GetProcesses()
            .Select(p => (Name: SafeProcessName(p), Bytes: SafeWorkingSet(p)))
            .Where(x => x.Bytes > 0)
            .OrderByDescending(x => x.Bytes).Take(8);
        Log("Maiores consumidores de RAM agora:");
        foreach (var (name, bytes) in top) Log($"  {name}: {FormatBytes(bytes)}");
        Log("WSL e suas tarefas nunca são tocados pelo Swallow.");
    }

    private static string SafeProcessName(Process p)
    {
        try { return p.ProcessName; } catch { return "?"; }
    }

    private static long SafeWorkingSet(Process p)
    {
        try { return p.WorkingSet64; } catch { return 0; }
    }

    public static (long Total, long Available, int LoadPercent) MemoryInfo()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return (0, 0, 0);
        return ((long)status.TotalPhys, (long)status.AvailPhys, (int)status.MemoryLoad);
    }

    // --------------------------------------------------------------- revert

    public void RevertLatest()
    {
        var backupsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Swallow", "backups");
        var latest = Directory.Exists(backupsRoot)
            ? Directory.GetDirectories(backupsRoot)
                .Select(d => Path.Combine(d, "state.json"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTime)
                .FirstOrDefault()
            : null;
        if (latest is null)
        {
            Log("Nenhum estado de reversão encontrado.");
            return;
        }

        var state = JsonSerializer.Deserialize<BackupState>(File.ReadAllText(latest));
        if (state is null)
        {
            Log("Arquivo de estado inválido; nada foi revertido.");
            return;
        }
        Log($"Revertendo ajustes de {state.CreatedAt:dd/MM/yyyy HH:mm} ({latest}).");
        Progress(10);

        foreach (var item in state.Registry)
        {
            try
            {
                var hive = Enum.Parse<RegistryHive>(item.Hive);
                using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default)
                    .CreateSubKey(item.KeyPath, writable: true);
                if (!item.Existed)
                    key.DeleteValue(item.ValueName, throwOnMissingValue: false);
                else if (item.Kind == nameof(RegistryValueKind.DWord))
                    key.SetValue(item.ValueName, int.Parse(item.Value ?? "0"), RegistryValueKind.DWord);
                else
                    key.SetValue(item.ValueName, item.Value ?? "", RegistryValueKind.String);
            }
            catch (Exception ex)
            {
                Log($"Falha ao restaurar {item.KeyPath} :: {item.ValueName} ({ex.Message}).");
            }
        }
        Log($"Registro restaurado ({state.Registry.Count} valores).");
        Progress(40);

        foreach (var ps in state.PowerSettings)
        {
            RunProcess("powercfg.exe",
                $"/setacvalueindex SCHEME_CURRENT {ps.SubGroup} {ps.Setting} {ps.AcValue}", 30_000);
            RunProcess("powercfg.exe",
                $"/setdcvalueindex SCHEME_CURRENT {ps.SubGroup} {ps.Setting} {ps.DcValue}", 30_000);
        }
        if (state.PowerSettings.Count > 0)
        {
            RunProcess("powercfg.exe", "/setactive SCHEME_CURRENT", 30_000);
            Log("Configurações de energia (core parking etc.) restauradas.");
        }

        if (!string.IsNullOrWhiteSpace(state.PreviousPowerScheme))
            RunTool("powercfg.exe", $"/setactive {state.PreviousPowerScheme}",
                "Plano de energia anterior restaurado.");
        if (!string.IsNullOrWhiteSpace(state.CreatedPowerScheme) &&
            state.CreatedPowerScheme != state.PreviousPowerScheme)
            RunTool("powercfg.exe", $"/delete {state.CreatedPowerScheme}",
                "Plano Desempenho Máximo criado pelo Swallow removido.");
        Progress(60);

        foreach (var service in state.Services)
        {
            RunTool("sc.exe", $"config {service.Name} start= {service.StartType}",
                $"Serviço {service.Name} voltou para início '{service.StartType}'.");
            if (service.WasRunning)
                RunTool("sc.exe", $"start {service.Name}", null);
        }

        foreach (var task in state.Tasks.Where(t => t.WasEnabled))
            RunTool("schtasks.exe", $"/change /tn \"{task.Path}\" /enable",
                $"Tarefa reativada: {task.Path}");

        foreach (var dns in state.Dns)
        {
            if (dns.Servers.Count > 0)
                RunProcess("powershell.exe",
                    $"-NoProfile -Command \"Set-DnsClientServerAddress -InterfaceAlias '{dns.InterfaceAlias}' " +
                    $"-ServerAddresses {string.Join(",", dns.Servers)}\"", 60_000);
            else
                RunProcess("powershell.exe",
                    $"-NoProfile -Command \"Set-DnsClientServerAddress -InterfaceAlias '{dns.InterfaceAlias}' -ResetServerAddresses\"",
                    60_000);
            Log($"DNS de '{dns.InterfaceAlias}' restaurado.");
        }
        Progress(90);

        if (state.RemovedApps.Count > 0)
            Log("Apps removidos não voltam automaticamente; reinstale pela Microsoft Store se quiser: " +
                string.Join(", ", state.RemovedApps));
        Progress(100);
        Log("Reversão concluída. Reinicie para todos os ajustes valerem.");
    }

    // -------------------------------------------------------------- cleanup

    private static IEnumerable<string> TempDirectories()
    {
        var candidates = new[]
        {
            Path.GetTempPath(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\Windows\INetCache"),
        };
        return candidates.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void CleanTempFiles()
    {
        long freed = 0; var files = 0;
        foreach (var dir in TempDirectories())
        {
            var (bytes, count) = DeleteOldFiles(dir, TimeSpan.FromHours(24));
            freed += bytes; files += count;
        }
        Log($"Temporários limpos: {files} arquivos, {FormatBytes(freed)} liberados.");
    }

    private void CleanCrashDumps()
    {
        long freed = 0; var files = 0;
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Microsoft\Windows\WER\ReportArchive"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Microsoft\Windows\WER\ReportQueue"),
        };
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            var (bytes, count) = DeleteOldFiles(dir, TimeSpan.FromDays(7));
            freed += bytes; files += count;
        }
        Log($"Relatórios de erro antigos limpos: {files} arquivos, {FormatBytes(freed)} liberados.");
    }

    private void CleanShaderCache()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dirs = new[]
        {
            Path.Combine(local, "D3DSCache"),
            Path.Combine(local, @"NVIDIA\DXCache"),
            Path.Combine(local, @"NVIDIA\GLCache"),
            Path.Combine(local, @"AMD\DxCache"),
            Path.Combine(local, @"AMD\GLCache"),
            Path.Combine(local, @"Intel\ShaderCache"),
        };
        long freed = 0; var files = 0;
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            var (bytes, count) = DeleteOldFiles(dir, TimeSpan.Zero);
            freed += bytes; files += count;
        }
        Log($"Cache de shaders limpo: {files} arquivos, {FormatBytes(freed)} liberados. " +
            "A primeira partida recompila shaders e pode engasgar.");
    }

    private void CleanThumbnailCache()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\Windows\Explorer");
        if (!Directory.Exists(dir)) return;
        long freed = 0; var files = 0;
        foreach (var file in Directory.GetFiles(dir, "*.db"))
        {
            var name = Path.GetFileName(file);
            if (!name.StartsWith("thumbcache", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("iconcache", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var info = new FileInfo(file);
                var length = info.Length;
                info.Delete();
                freed += length; files++;
            }
            catch { /* Explorer holds some of these open; skip */ }
        }
        Log($"Cache de miniaturas/ícones limpo: {files} arquivos, {FormatBytes(freed)} liberados.");
    }

    private void CleanWindowsUpdateCache()
    {
        var download = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"SoftwareDistribution\Download");
        if (!Directory.Exists(download))
        {
            Log("Cache do Windows Update não encontrado; nada a limpar.");
            return;
        }
        Log("Limpando cache do Windows Update (serviços pausados e retomados)...");
        RunTool("net.exe", "stop wuauserv", null);
        RunTool("net.exe", "stop bits", null);
        try
        {
            var (bytes, count) = DeleteOldFiles(download, TimeSpan.Zero);
            Log($"Cache do Windows Update limpo: {count} arquivos, {FormatBytes(bytes)} liberados.");
        }
        finally
        {
            RunTool("net.exe", "start bits", null);
            RunTool("net.exe", "start wuauserv", null);
            Log("Serviços do Windows Update retomados.");
        }
    }

    private void EmptyRecycleBin()
    {
        var result = SHEmptyRecycleBin(IntPtr.Zero, null, 0x00000001 | 0x00000002 | 0x00000004);
        Log(result == 0 ? "Lixeira esvaziada." : "Lixeira já estava vazia ou não pôde ser esvaziada.");
    }

    private void ComponentCleanup()
    {
        Log("Limpando componentes antigos do Windows (DISM, pode levar vários minutos)...");
        var (exit, _) = RunProcess("dism.exe",
            "/Online /Cleanup-Image /StartComponentCleanup", 1_800_000);
        Log(exit == 0
            ? "Limpeza de componentes concluída (atualizações antigas removidas do WinSxS)."
            : "DISM não concluiu a limpeza de componentes.");
    }

    private void SsdRetrim()
    {
        var drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
        Log($"Executando TRIM/otimização no disco do sistema ({drive})...");
        var (exit, _) = RunProcess("powershell.exe",
            $"-NoProfile -Command \"Optimize-Volume -DriveLetter {drive.TrimEnd(':')} -ReTrim -Verbose\"",
            900_000);
        Log(exit == 0 ? "TRIM executado." : "TRIM não pôde ser executado neste disco.");
    }

    private static (long Bytes, int Count) DeleteOldFiles(string root, TimeSpan minAge)
    {
        long bytes = 0; var count = 0;
        var cutoff = DateTime.Now - minAge;
        foreach (var file in EnumerateFilesSafe(root))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.LastWriteTime > cutoff) continue;
                var length = info.Length;
                info.Attributes = FileAttributes.Normal;
                info.Delete();
                bytes += length; count++;
            }
            catch { /* locked file: leave it */ }
        }
        RemoveEmptyDirectories(root);
        return (bytes, count);
    }

    private static long MeasureDirectory(string root, TimeSpan minAge)
    {
        long bytes = 0;
        var cutoff = DateTime.Now - minAge;
        foreach (var file in EnumerateFilesSafe(root))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.LastWriteTime <= cutoff) bytes += info.Length;
            }
            catch { }
        }
        return bytes;
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            string[] files, dirs;
            try
            {
                files = Directory.GetFiles(current);
                dirs = Directory.GetDirectories(current);
            }
            catch { continue; }
            foreach (var file in files) yield return file;
            foreach (var dir in dirs)
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(dir);
                }
                catch { }
            }
        }
    }

    private static void RemoveEmptyDirectories(string root)
    {
        try
        {
            foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0 &&
                        !Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
                catch { }
            }
        }
        catch { }
    }

    // -------------------------------------------------------- gaming tweaks

    private void ApplyMmcssGaming()
    {
        // MMCSS: give the "Games" task profile high scheduling/GPU priority and
        // stop Windows reserving 20% CPU for background work + network throttle.
        const string profile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        SetRegistry(RegistryHive.LocalMachine, profile, "NetworkThrottlingIndex", -1);
        SetRegistry(RegistryHive.LocalMachine, profile, "SystemResponsiveness", 0);
        const string games = profile + @"\Tasks\Games";
        SetRegistry(RegistryHive.LocalMachine, games, "GPU Priority", 8);
        SetRegistry(RegistryHive.LocalMachine, games, "Priority", 6);
        SetRegistry(RegistryHive.LocalMachine, games, "Scheduling Category", "High");
        SetRegistry(RegistryHive.LocalMachine, games, "SFIO Priority", "High");
        SetRegistry(RegistryHive.LocalMachine, games, "Background Only", "False");
        Log("MMCSS ajustado para jogos: prioridade alta de CPU/GPU, sem reserva de 20% " +
            "para segundo plano e sem throttling de rede (vale após reiniciar).");
    }

    private void DisableSuggestionsAds()
    {
        const string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        foreach (var name in new[]
                 {
                     "SubscribedContent-338387Enabled", "SubscribedContent-338388Enabled",
                     "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled",
                     "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled",
                     "SubscribedContent-353698Enabled", "SilentInstalledAppsEnabled",
                     "SystemPaneSuggestionsEnabled", "SoftLandingEnabled",
                 })
            SetRegistry(RegistryHive.CurrentUser, cdm, name, 0);
        SetRegistry(RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0);
        SetRegistry(RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0);
        Log("Sugestões, anúncios do sistema e apps silenciosos desativados.");
    }

    private void SetUltimatePerformancePower()
    {
        _state.PreviousPowerScheme = GetActivePowerSchemeGuid();
        // Duplicate the hidden Ultimate Performance scheme; fall back to the
        // built-in High performance scheme where duplication is not allowed.
        var (exit, output) = RunProcess("powercfg.exe",
            "-duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61", 30_000);
        var guid = Regex.Match(output,
            "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}").Value;
        if (exit == 0 && guid.Length > 0)
        {
            _state.CreatedPowerScheme = guid;
            var (setExit, _) = RunProcess("powercfg.exe", $"/setactive {guid}", 30_000);
            if (setExit == 0)
            {
                Log("Plano Desempenho Máximo (Ultimate Performance) ativado. " +
                    "Em notebook gasta mais bateria e esquenta mais.");
                return;
            }
        }
        const string highPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        var (hpExit, _) = RunProcess("powercfg.exe", $"/setactive {highPerformance}", 30_000);
        Log(hpExit == 0
            ? "Plano Alto desempenho ativado (Desempenho Máximo indisponível nesta máquina)."
            : "Não foi possível ativar plano de alto desempenho.");
    }

    private void DisableCoreParking()
    {
        // Keep all cores unparked and the CPU floor at 100% on AC power.
        // Previous AC/DC values are parsed and recorded for exact revert.
        foreach (var setting in new[] { "CPMINCORES", "CPMAXCORES", "PROCTHROTTLEMIN" })
        {
            var (_, query) = RunProcess("powercfg.exe",
                $"/query SCHEME_CURRENT SUB_PROCESSOR {setting}", 30_000);
            var indexes = Regex.Matches(query, "0x[0-9a-fA-F]+")
                .Select(m => Convert.ToInt32(m.Value, 16)).ToList();
            if (indexes.Count >= 2)
                _state.PowerSettings.Add(new PowerSettingBackup
                {
                    SubGroup = "SUB_PROCESSOR",
                    Setting = setting,
                    AcValue = indexes[^2],
                    DcValue = indexes[^1],
                });
            RunProcess("powercfg.exe",
                $"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR {setting} 100", 30_000);
        }
        // PCIe link-state power management off on AC (GPU/NVMe wake latency).
        var (_, aspmQuery) = RunProcess("powercfg.exe",
            "/query SCHEME_CURRENT SUB_PCIEXPRESS ASPM", 30_000);
        var aspm = Regex.Matches(aspmQuery, "0x[0-9a-fA-F]+")
            .Select(m => Convert.ToInt32(m.Value, 16)).ToList();
        if (aspm.Count >= 2)
            _state.PowerSettings.Add(new PowerSettingBackup
            {
                SubGroup = "SUB_PCIEXPRESS", Setting = "ASPM",
                AcValue = aspm[^2], DcValue = aspm[^1],
            });
        RunProcess("powercfg.exe", "/setacvalueindex SCHEME_CURRENT SUB_PCIEXPRESS ASPM 0", 30_000);
        RunProcess("powercfg.exe", "/setactive SCHEME_CURRENT", 30_000);
        Log("Core parking desativado e piso de CPU em 100% na tomada; " +
            "economia de energia do PCIe desligada na tomada.");
    }

    private void DisableNagle()
    {
        const string interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        using var root = Registry.LocalMachine.OpenSubKey(interfaces);
        if (root is null)
        {
            Log("Interfaces de rede não encontradas; Nagle não alterado.");
            return;
        }
        var changed = 0;
        foreach (var name in root.GetSubKeyNames())
        {
            using var key = root.OpenSubKey(name);
            var ip = key?.GetValue("DhcpIPAddress") as string ?? key?.GetValue("IPAddress") as string;
            if (string.IsNullOrWhiteSpace(ip) || ip == "0.0.0.0") continue;
            var path = interfaces + "\\" + name;
            SetRegistry(RegistryHive.LocalMachine, path, "TcpAckFrequency", 1);
            SetRegistry(RegistryHive.LocalMachine, path, "TCPNoDelay", 1);
            SetRegistry(RegistryHive.LocalMachine, path, "TcpDelAckTicks", 0);
            changed++;
        }
        Log(changed > 0
            ? $"Algoritmo de Nagle desativado em {changed} interface(s) - menos atraso em pacotes pequenos (vale após reiniciar)."
            : "Nenhuma interface ativa encontrada para o ajuste de Nagle.");
    }

    private void TuneNetworkStack()
    {
        RunTool("netsh.exe", "interface tcp set global autotuninglevel=normal",
            "TCP autotuning em normal.");
        RunTool("netsh.exe", "interface tcp set global rss=enabled", "RSS de rede ativado.");
        RunTool("netsh.exe", "interface tcp set global ecncapability=disabled",
            "ECN desativado (evita negociação extra com roteadores problemáticos).");
        Log("Nota: os ajustes netsh acima são os padrões recomendados; a reversão " +
            "não os desfaz porque já são o estado normal do Windows.");
    }

    private void SetCloudflareDns()
    {
        var script =
            "Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | ForEach-Object { " +
            "$dns = Get-DnsClientServerAddress -InterfaceAlias $_.Name -AddressFamily IPv4; " +
            "[pscustomobject]@{ InterfaceAlias = $_.Name; Servers = @($dns.ServerAddresses) } } " +
            "| ConvertTo-Json -Compress";
        var (exit, output) = RunProcess("powershell.exe", $"-NoProfile -Command \"{script}\"", 60_000);
        if (exit != 0 || string.IsNullOrWhiteSpace(output))
        {
            Log("Não foi possível ler os adaptadores de rede; DNS não alterado.");
            return;
        }
        try
        {
            using var doc = JsonDocument.Parse(output);
            var items = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { doc.RootElement };
            foreach (var item in items)
            {
                var alias = item.GetProperty("InterfaceAlias").GetString() ?? "";
                var servers = new List<string>();
                if (item.TryGetProperty("Servers", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    servers.AddRange(arr.EnumerateArray()
                        .Select(s => s.GetString() ?? "").Where(s => s.Length > 0));
                _state.Dns.Add(new DnsBackup { InterfaceAlias = alias, Servers = servers });
                RunProcess("powershell.exe",
                    $"-NoProfile -Command \"Set-DnsClientServerAddress -InterfaceAlias '{alias}' " +
                    "-ServerAddresses 1.1.1.1,1.0.0.1\"", 60_000);
                Log($"DNS de '{alias}' definido para Cloudflare (1.1.1.1 / 1.0.0.1). " +
                    $"Anterior: {(servers.Count > 0 ? string.Join(", ", servers) : "automático (DHCP)")}.");
            }
            RunTool("ipconfig.exe", "/flushdns", null);
        }
        catch (Exception ex)
        {
            Log($"Falha ao ajustar DNS ({ex.Message}); nada foi forçado.");
        }
    }

    private void DisableTelemetryTasks()
    {
        var tasks = new[]
        {
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            @"\Microsoft\Windows\Maps\MapsUpdateTask",
            @"\Microsoft\Windows\Feedback\Siuf\DmClient",
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
        };
        foreach (var task in tasks)
        {
            var (exit, query) = RunProcess("schtasks.exe", $"/query /tn \"{task}\" /fo LIST", 30_000);
            if (exit != 0) continue;
            var wasEnabled = !query.Contains("Disabled", StringComparison.OrdinalIgnoreCase) &&
                             !query.Contains("Desabilitado", StringComparison.OrdinalIgnoreCase);
            _state.Tasks.Add(new TaskBackup { Path = task, WasEnabled = wasEnabled });
            if (!wasEnabled) continue;
            var (disableExit, _) = RunProcess("schtasks.exe",
                $"/change /tn \"{task}\" /disable", 30_000);
            Log(disableExit == 0
                ? $"Tarefa de telemetria desativada: {task}"
                : $"Não foi possível desativar a tarefa {task}.");
        }
    }

    private void EnableGpuMsiMode()
    {
        // Message-Signaled Interrupts for the display adapter: lower interrupt
        // latency than legacy line-based interrupts on many systems. Only
        // touched where the driver already exposes the MSI properties key.
        const string displayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";
        const string enumPci = @"SYSTEM\CurrentControlSet\Enum\PCI";
        using var root = Registry.LocalMachine.OpenSubKey(enumPci);
        if (root is null)
        {
            Log("Enumeração PCI não encontrada; MSI não alterado.");
            return;
        }
        var changed = 0;
        foreach (var device in root.GetSubKeyNames())
        {
            using var deviceKey = root.OpenSubKey(device);
            if (deviceKey is null) continue;
            foreach (var instance in deviceKey.GetSubKeyNames())
            {
                var instancePath = $@"{enumPci}\{device}\{instance}";
                using var instanceKey = Registry.LocalMachine.OpenSubKey(instancePath);
                var classGuid = instanceKey?.GetValue("ClassGUID") as string;
                if (!string.Equals(classGuid, displayClass, StringComparison.OrdinalIgnoreCase))
                    continue;
                var msiPath = instancePath +
                    @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
                using var msiKey = Registry.LocalMachine.OpenSubKey(msiPath);
                if (msiKey is null)
                {
                    Log("GPU encontrada, mas o driver não expõe a chave MSI; nada alterado nela.");
                    continue;
                }
                var current = msiKey.GetValue("MSISupported") as int? ?? 0;
                if (current == 1)
                {
                    Log("GPU já está em modo MSI.");
                    continue;
                }
                SetRegistry(RegistryHive.LocalMachine, msiPath, "MSISupported", 1);
                changed++;
            }
        }
        if (changed > 0)
            Log($"Modo MSI ativado em {changed} GPU(s) - vale após reiniciar. " +
                "Se houver qualquer instabilidade de vídeo, reverta e reinicie.");
    }

    private void RemoveBloatApps()
    {
        var apps = new[]
        {
            "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.GetHelp",
            "Microsoft.Getstarted", "Microsoft.MicrosoftSolitaireCollection",
            "Clipchamp.Clipchamp", "SpotifyAB.SpotifyMusic",
            "Microsoft.WindowsFeedbackHub", "Microsoft.People",
            "king.com.CandyCrushSaga", "king.com.CandyCrushSodaSaga",
            "Disney.37853FC22B2CE", "BytedancePte.Ltd.TikTok",
        };
        foreach (var app in apps)
        {
            var (exit, output) = RunProcess("powershell.exe",
                $"-NoProfile -Command \"Get-AppxPackage -Name '{app}' | Remove-AppxPackage; " +
                $"if (Get-AppxPackage -Name '{app}') {{ 'still' }} else {{ 'gone' }}\"", 120_000);
            if (exit == 0 && output.Contains("gone"))
            {
                _state.RemovedApps.Add(app);
                Log($"App removido (reinstalável pela Microsoft Store): {app}");
            }
        }
        Log(_state.RemovedApps.Count > 0
            ? $"Debloat concluído: {_state.RemovedApps.Count} app(s) removidos para este usuário."
            : "Debloat: nenhum app da lista estava instalado.");
    }

    // ----------------------------------------------------- session / memory

    /// <summary>
    /// Purges the standby list. Deliberately opt-in and meant to be used
    /// BEFORE launching a game (frees cached pages so the game gets clean
    /// RAM), never during play, where it would force disk re-reads.
    /// </summary>
    public void PurgeStandbyList()
    {
        if (!EnablePrivilege("SeProfileSingleProcessPrivilege"))
        {
            Log("Sem privilégio para limpar a standby list (execute como administrador).");
            return;
        }
        var command = 4; // MemoryPurgeStandbyList
        var status = NtSetSystemInformation(80, ref command, sizeof(int));
        Log(status == 0
            ? "Standby list limpa. Abra o jogo agora para ele ocupar RAM limpa."
            : $"Limpeza da standby list recusada pelo Windows (status {status}).");
    }

    private static bool EnablePrivilege(string name)
    {
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x0020 | 0x0008, out var token))
            return false;
        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid)) return false;
            var privileges = new TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = 0x00000002, // SE_PRIVILEGE_ENABLED
            };
            return AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { CloseHandle(token); }
    }

    // -------------------------------------------------------------- helpers

    private bool CreateRestorePoint()
    {
        Log("Criando ponto de restauração do sistema (pode levar um minuto)...");
        var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var script =
            $"Enable-ComputerRestore -Drive '{drive}' -ErrorAction SilentlyContinue; " +
            "Checkpoint-Computer -Description 'Swallow - antes da otimização' " +
            "-RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop";
        var (exitCode, output) = RunProcess("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"", timeoutMs: 240_000);
        if (exitCode == 0)
        {
            Log("Ponto de restauração criado.");
            return true;
        }
        Log("Não foi possível criar o ponto de restauração (limite de um a cada 24 horas, " +
            "ou desativado)." +
            (string.IsNullOrWhiteSpace(output) ? "" : $" Detalhe: {FirstLine(output)}"));
        return false;
    }

    private void ExportRegistryKeys()
    {
        var keys = new[]
        {
            (@"HKCU\Software\Microsoft\GameBar", "gamebar.reg"),
            (@"HKCU\System\GameConfigStore", "gameconfigstore.reg"),
            (@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "graphicsdrivers.reg"),
            (@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "mmcss.reg"),
            (@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "contentdelivery.reg"),
            (@"HKCU\Control Panel\Mouse", "mouse.reg"),
        };
        foreach (var (key, file) in keys)
            RunProcess("reg.exe", $"export \"{key}\" \"{Path.Combine(BackupDirectory, file)}\" /y",
                timeoutMs: 30_000);
        Log($"Backup das chaves de registro exportado para {BackupDirectory}.");
    }

    private void SetRegistry(RegistryHive hive, string keyPath, string valueName, object value)
    {
        RecordRegistryValue(hive, keyPath, valueName);
        using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default)
            .CreateSubKey(keyPath, writable: true);
        key.SetValue(valueName, value,
            value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    private void RecordRegistryValue(RegistryHive hive, string keyPath, string valueName)
    {
        var id = $"{hive}|{keyPath}|{valueName}";
        if (!_recorded.Add(id)) return;
        var backup = new RegistryBackup
        {
            Hive = hive.ToString(), KeyPath = keyPath, ValueName = valueName,
        };
        using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default).OpenSubKey(keyPath);
        var existing = key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (existing is not null && key is not null)
        {
            backup.Existed = true;
            backup.Kind = key.GetValueKind(valueName).ToString();
            backup.Value = existing.ToString();
        }
        _state.Registry.Add(backup);
    }

    private string? GetActivePowerScheme()
    {
        var (_, output) = RunProcess("powercfg.exe", "/getactivescheme", 30_000);
        return string.IsNullOrWhiteSpace(output) ? null : FirstLine(output);
    }

    private string? GetActivePowerSchemeGuid()
    {
        var text = GetActivePowerScheme();
        if (text is null) return null;
        foreach (var token in text.Split(' ', '(', ')'))
            if (Guid.TryParse(token, out var guid)) return guid.ToString();
        return null;
    }

    private void DisableService(string name, string successMessage)
    {
        var (qcExit, query) = RunProcess("sc.exe", $"qc {name}", 30_000);
        if (qcExit != 0)
        {
            Log($"Serviço {name} não existe nesta máquina; ignorado.");
            return;
        }
        var startType = query.Contains("AUTO_START") ? "auto"
            : query.Contains("DEMAND_START") ? "demand"
            : query.Contains("DISABLED") ? "disabled"
            : "demand";
        var (_, status) = RunProcess("sc.exe", $"query {name}", 30_000);
        _state.Services.Add(new ServiceBackup
        {
            Name = name, StartType = startType, WasRunning = status.Contains("RUNNING"),
        });
        RunTool("sc.exe", $"stop {name}", null);
        var (exitCode, _) = RunProcess("sc.exe", $"config {name} start= disabled", 30_000);
        Log(exitCode == 0 ? successMessage : $"Não foi possível desativar o serviço {name}.");
    }

    private static int CountStartupPrograms()
    {
        var count = 0;
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default)
                .OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            count += key?.ValueCount ?? 0;
        }
        var startupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if (Directory.Exists(startupFolder))
            count += Directory.GetFiles(startupFolder).Length;
        return count;
    }

    private void SaveState()
    {
        File.WriteAllText(Path.Combine(BackupDirectory, "state.json"),
            JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true }),
            Encoding.UTF8);
    }

    private void RunTool(string fileName, string arguments, string? successMessage)
    {
        var (exitCode, _) = RunProcess(fileName, arguments, 60_000);
        if (successMessage is not null)
            Log(exitCode == 0 ? successMessage : $"Comando falhou: {fileName} {arguments}");
    }

    internal static (int ExitCode, string Output) RunProcess(
        string fileName, string arguments, int timeoutMs)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
            };
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return (-1, "timeout");
            }
            return (process.ExitCode,
                (output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult()).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

    public static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.##} {units[unit]}";
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll,
        ref TokenPrivileges newState, int bufferLength, IntPtr previous, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public int PrivilegeCount;
        public long Luid;
        public int Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }
}

/// <summary>
/// Live game-session helpers: 0.5 ms timer resolution while Swallow stays
/// open, and raising a chosen game's process priority. Both are session
/// only and disappear when the game/Swallow closes - nothing is persisted.
/// </summary>
public static class GameSession
{
    private static bool _timerRaised;

    public static bool SetTimerResolution(bool high)
    {
        var status = NtSetTimerResolution(5000, high, out var current);
        _timerRaised = high && status == 0;
        return status == 0;
    }

    public static bool TimerRaised => _timerRaised;

    public static List<string> RunningWindowProcesses()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero && p.ProcessName.Length > 0)
                    names.Add(p.ProcessName);
            }
            catch { }
            finally { p.Dispose(); }
        }
        return names.ToList();
    }

    public static string Prioritize(string processName)
    {
        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        var processes = Process.GetProcessesByName(name);
        if (processes.Length == 0)
            return $"Processo '{name}' não encontrado. Abra o jogo primeiro.";
        var done = 0;
        foreach (var p in processes)
        {
            try
            {
                p.PriorityClass = ProcessPriorityClass.High;
                p.ProcessorAffinity = (IntPtr)((1L << Math.Min(Environment.ProcessorCount, 62)) - 1);
                done++;
            }
            catch { /* protected process */ }
            finally { p.Dispose(); }
        }
        return done > 0
            ? $"'{name}' em prioridade Alta com todos os núcleos ({done} processo(s)). Vale até o jogo fechar."
            : $"Não foi possível elevar a prioridade de '{name}' (processo protegido).";
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(int desiredResolution, bool set, out int currentResolution);
}
