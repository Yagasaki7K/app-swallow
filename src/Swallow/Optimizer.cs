using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Swallow;

/// <summary>Options selected in the UI. Defaults are the safe set.</summary>
public sealed class OptimizeOptions
{
    public bool RestorePoint { get; set; } = true;
    public bool CleanTemp { get; set; } = true;
    public bool CleanCrashDumps { get; set; } = true;
    public bool FlushDns { get; set; } = true;
    public bool GameMode { get; set; } = true;
    public bool DisableGameDvr { get; set; } = true;
    public bool GpuScheduling { get; set; } = true;
    public bool HighPerformancePower { get; set; } = true;

    // Opt-in only: each of these has a real trade-off, so none is a default.
    public bool CleanShaderCache { get; set; }
    public bool EmptyRecycleBin { get; set; }
    public bool CleanWindowsUpdateCache { get; set; }
    public bool DisableMouseAcceleration { get; set; }
    public bool VisualEffectsPerformance { get; set; }
    public bool DisableSysMain { get; set; }
    public bool DisableDiagTrack { get; set; }
}

/// <summary>Everything needed to undo one optimization run.</summary>
public sealed class BackupState
{
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string? PreviousPowerScheme { get; set; }
    public List<RegistryBackup> Registry { get; set; } = new();
    public List<ServiceBackup> Services { get; set; } = new();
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

/// <summary>
/// Safe, reversible Windows optimizations.
///
/// Design rules, on purpose:
/// - Never kills user processes and never touches WSL, Docker or virtual disks.
/// - Never purges the standby list or trims other processes' working sets:
///   that "free RAM" trick forces Windows to re-read data from disk and makes
///   games stutter. Windows already reclaims cached memory on demand.
/// - No registry "cleaner", no debloat scripts, no disabling security features.
/// - Every registry value, power scheme and service start type is recorded
///   before it changes, so Revert can put it back exactly as it was.
/// </summary>
public sealed class Optimizer
{
    private readonly Action<string> _log;
    private readonly BackupState _state = new();
    private readonly HashSet<string> _recorded = new(StringComparer.OrdinalIgnoreCase);

    public string BackupDirectory { get; }
    public string LogFile { get; }

    public Optimizer(Action<string> log)
    {
        _log = log;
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

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // ------------------------------------------------------------------ run

    /// <returns>false when the restore point failed and the user chose to abort.</returns>
    public bool Run(OptimizeOptions options, Func<bool> continueWithoutRestorePoint)
    {
        Log("Swallow 1.0.0 - iniciando otimização segura.");
        if (!IsAdministrator())
            Log("Aviso: sem privilégios de administrador; alguns ajustes podem falhar.");

        if (options.RestorePoint && !CreateRestorePoint())
        {
            if (!continueWithoutRestorePoint())
            {
                Log("Cancelado pelo usuário: ponto de restauração não foi criado.");
                return false;
            }
            Log("Continuando sem ponto de restauração, por escolha do usuário. " +
                "O backup de registro continua sendo feito.");
        }

        ExportRegistryKeys();

        if (options.CleanTemp) CleanTempFiles();
        if (options.CleanCrashDumps) CleanCrashDumps();
        if (options.CleanShaderCache) CleanShaderCache();
        if (options.CleanWindowsUpdateCache) CleanWindowsUpdateCache();
        if (options.EmptyRecycleBin) EmptyRecycleBin();
        if (options.FlushDns) RunTool("ipconfig.exe", "/flushdns", "Cache DNS limpo.");

        if (options.GameMode)
        {
            SetRegistry(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1);
            SetRegistry(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1);
            Log("Modo de Jogo do Windows ativado.");
        }

        if (options.DisableGameDvr)
        {
            // Background recording costs GPU/CPU while playing. This turns off
            // capture only; the Game Bar overlay itself stays available.
            SetRegistry(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0);
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
            Log("Gravacao em segundo plano (Game DVR) desativada. Clipes automáticos param de ser gravados.");
        }

        if (options.GpuScheduling)
        {
            SetRegistry(RegistryHive.LocalMachine,
                @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2);
            Log("Agendamento de GPU acelerado por hardware ativado (vale após reiniciar).");
        }

        if (options.HighPerformancePower) SetHighPerformancePower();

        if (options.DisableMouseAcceleration)
        {
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "0");
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "0");
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "0");
            Log("Aceleração do mouse desativada (vale após sair e entrar na conta).");
        }

        if (options.VisualEffectsPerformance)
        {
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2);
            SetRegistry(RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0);
            SetRegistry(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "0");
            Log("Efeitos visuais ajustados para desempenho (vale após reiniciar o Explorer ou a conta).");
        }

        if (options.DisableSysMain) DisableService("SysMain",
            "SysMain desativado. Em SSD o ganho costuma ser pequeno; reverta se algo piorar.");
        if (options.DisableDiagTrack) DisableService("DiagTrack",
            "DiagTrack (telemetria) desativado.");

        SaveState();
        Log($"Concluído. Backup e estado de reversão em: {BackupDirectory}");
        Log($"Log completo em: {LogFile}");
        return true;
    }

    // ------------------------------------------------------------- analysis

    public void Analyze()
    {
        Log("--- Análise (nada e alterado) ---");

        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref status))
        {
            Log($"Memória RAM: {FormatBytes((long)status.AvailPhys)} livres de " +
                $"{FormatBytes((long)status.TotalPhys)} ({status.MemoryLoad}% em uso).");
            Log("Memória em cache/standby não e desperdício: o Windows libera na hora " +
                "quando um jogo precisa. Por isso o Swallow não forca limpeza de RAM.");
        }

        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        try
        {
            var drive = new DriveInfo(systemDrive);
            Log($"Disco do sistema ({systemDrive}): {FormatBytes(drive.AvailableFreeSpace)} livres " +
                $"de {FormatBytes(drive.TotalSize)}.");
        }
        catch (Exception ex) { Log($"Disco do sistema: não foi possivel ler ({ex.Message})."); }

        long tempBytes = 0;
        foreach (var dir in TempDirectories())
            tempBytes += MeasureDirectory(dir, TimeSpan.FromHours(24));
        Log($"Temporários com mais de 24h prontos para limpeza: {FormatBytes(tempBytes)}.");

        Log($"Plano de energia atual: {GetActivePowerScheme() ?? "desconhecido"}");
        Log($"Programas iniciando com o Windows (apenas leitura): {CountStartupPrograms()} entradas. " +
            "Desative os que não usa em Configurações > Aplicativos > Inicialização.");
        Log($"WSL e tarefas abertas não sao tocados pelo Swallow.");
    }

    // --------------------------------------------------------------- revert

    public void RevertLatest()
    {
        var backupsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Swallow", "backups");
        if (!Directory.Exists(backupsRoot))
        {
            Log("Nenhum backup encontrado para reverter.");
            return;
        }

        var latest = Directory.GetDirectories(backupsRoot)
            .Select(d => Path.Combine(d, "state.json"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTime)
            .FirstOrDefault();
        if (latest is null)
        {
            Log("Nenhum estado de reversão encontrado.");
            return;
        }

        var state = JsonSerializer.Deserialize<BackupState>(File.ReadAllText(latest));
        if (state is null)
        {
            Log("Arquivo de estado invalido; nada foi revertido.");
            return;
        }

        Log($"Revertendo ajustes de {state.CreatedAt:dd/MM/yyyy HH:mm} ({latest}).");

        foreach (var item in state.Registry)
        {
            try
            {
                var hive = Enum.Parse<RegistryHive>(item.Hive);
                using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default)
                    .CreateSubKey(item.KeyPath, writable: true);
                if (!item.Existed)
                {
                    key.DeleteValue(item.ValueName, throwOnMissingValue: false);
                }
                else if (item.Kind == nameof(RegistryValueKind.DWord))
                {
                    key.SetValue(item.ValueName, int.Parse(item.Value ?? "0"), RegistryValueKind.DWord);
                }
                else
                {
                    key.SetValue(item.ValueName, item.Value ?? "", RegistryValueKind.String);
                }
                Log($"Registro restaurado: {item.Hive}\\{item.KeyPath} :: {item.ValueName}");
            }
            catch (Exception ex)
            {
                Log($"Falha ao restaurar {item.KeyPath} :: {item.ValueName} ({ex.Message}).");
            }
        }

        if (!string.IsNullOrWhiteSpace(state.PreviousPowerScheme))
            RunTool("powercfg.exe", $"/setactive {state.PreviousPowerScheme}",
                "Plano de energia anterior restaurado.");

        foreach (var service in state.Services)
        {
            RunTool("sc.exe", $"config {service.Name} start= {service.StartType}",
                $"Serviço {service.Name} voltou para início '{service.StartType}'.");
            if (service.WasRunning)
                RunTool("sc.exe", $"start {service.Name}", $"Serviço {service.Name} reiniciado.");
        }

        Log("Reversão concluida. Arquivos temporários apagados não voltam (eram descartáveis). " +
            "Reinicie o computador para todos os ajustes valerem.");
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
        long freed = 0;
        var files = 0;
        // Only files older than 24h: anything newer may belong to an installer
        // or app still running. Locked files are skipped, never forced.
        foreach (var dir in TempDirectories())
        {
            var (bytes, count) = DeleteOldFiles(dir, TimeSpan.FromHours(24));
            freed += bytes;
            files += count;
        }
        Log($"Temporários limpos: {files} arquivos, {FormatBytes(freed)} liberados.");
    }

    private void CleanCrashDumps()
    {
        long freed = 0;
        var files = 0;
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
            freed += bytes;
            files += count;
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
        long freed = 0;
        var files = 0;
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            var (bytes, count) = DeleteOldFiles(dir, TimeSpan.Zero);
            freed += bytes;
            files += count;
        }
        Log($"Cache de shaders limpo: {files} arquivos, {FormatBytes(freed)} liberados. " +
            "Os jogos recompilam os shaders no próximo uso, entao a primeira partida pode engasgar.");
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

        Log("Limpando cache do Windows Update (serviços pausados e retomados em seguida)...");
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
        const uint noConfirmation = 0x00000001;
        const uint noProgress = 0x00000002;
        const uint noSound = 0x00000004;
        var result = SHEmptyRecycleBin(IntPtr.Zero, null, noConfirmation | noProgress | noSound);
        Log(result == 0 ? "Lixeira esvaziada." : "Lixeira já estava vazia ou não pode ser esvaziada.");
    }

    /// <summary>Deletes files older than <paramref name="minAge"/> under one
    /// whitelisted directory. Skips reparse points and locked files.</summary>
    private static (long Bytes, int Count) DeleteOldFiles(string root, TimeSpan minAge)
    {
        long bytes = 0;
        var count = 0;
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
                bytes += length;
                count++;
            }
            catch
            {
                // Locked or protected file: leave it alone.
            }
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
            catch { /* unreadable file: ignore in the estimate */ }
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
            string[] files;
            string[] dirs;
            try
            {
                files = Directory.GetFiles(current);
                dirs = Directory.GetDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (var file in files) yield return file;
            foreach (var dir in dirs)
            {
                try
                {
                    // Never follow junctions/symlinks out of the cleanup root.
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(dir);
                }
                catch { /* skip unreadable directory */ }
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
                catch { /* keep non-empty or locked directories */ }
            }
        }
        catch { /* best effort only */ }
    }

    // -------------------------------------------------------------- tweaks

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
        Log("Não foi possivel criar o ponto de restauração. O Windows limita a criacao " +
            "a um a cada 24 horas e ele pode estar desativado." +
            (string.IsNullOrWhiteSpace(output) ? "" : $" Detalhe: {FirstLine(output)}"));
        return false;
    }

    private void ExportRegistryKeys()
    {
        var keys = new[]
        {
            (@"HKCU\Software\Microsoft\GameBar", "gamebar.reg"),
            (@"HKCU\System\GameConfigStore", "gameconfigstore.reg"),
            (@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "gamedvr.reg"),
            (@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "graphicsdrivers.reg"),
            (@"HKCU\Control Panel\Mouse", "mouse.reg"),
            (@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "visualeffects.reg"),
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
            Hive = hive.ToString(),
            KeyPath = keyPath,
            ValueName = valueName,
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

    private void SetHighPerformancePower()
    {
        _state.PreviousPowerScheme = GetActivePowerSchemeGuid();
        // SCHEME_MIN is the built-in High performance scheme. Unlike the
        // "Ultimate Performance" duplicate trick it exists on every install,
        // including laptops, and switching back is one command.
        const string highPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        var (exitCode, _) = RunProcess("powercfg.exe", $"/setactive {highPerformance}", 30_000);
        Log(exitCode == 0
            ? "Plano de energia Alto desempenho ativado. Em notebook, isso gasta mais bateria e esquenta mais."
            : "Não foi possivel ativar o plano Alto desempenho nesta máquina.");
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
        var (_, query) = RunProcess("sc.exe", $"qc {name}", 30_000);
        var startType = query.Contains("AUTO_START") ? "auto"
            : query.Contains("DEMAND_START") ? "demand"
            : query.Contains("DISABLED") ? "disabled"
            : "demand";
        var (_, status) = RunProcess("sc.exe", $"query {name}", 30_000);

        _state.Services.Add(new ServiceBackup
        {
            Name = name,
            StartType = startType,
            WasRunning = status.Contains("RUNNING"),
        });

        RunTool("sc.exe", $"stop {name}", null);
        var (exitCode, _) = RunProcess("sc.exe", $"config {name} start= disabled", 30_000);
        Log(exitCode == 0 ? successMessage : $"Não foi possivel desativar o serviço {name}.");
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
        var path = Path.Combine(BackupDirectory, "state.json");
        File.WriteAllText(path,
            JsonSerializer.Serialize(_state, new JsonSerializerOptions { WriteIndented = true }),
            Encoding.UTF8);
    }

    // -------------------------------------------------------------- helpers

    private void RunTool(string fileName, string arguments, string? successMessage)
    {
        var (exitCode, _) = RunProcess(fileName, arguments, 60_000);
        if (successMessage is not null)
            Log(exitCode == 0 ? successMessage : $"Comando falhou: {fileName} {arguments}");
    }

    private static (int ExitCode, string Output) RunProcess(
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
                try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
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
