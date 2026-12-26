using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Swallow;

public sealed class BenchmarkResult
{
    public DateTime At { get; set; } = DateTime.Now;
    public double CpuSingle { get; set; }   // SHA-256 MB/s, 1 thread
    public double CpuMulti { get; set; }    // SHA-256 MB/s, all threads
    public double MemoryCopyGBs { get; set; }
    public double DiskWriteMBs { get; set; }
    public double DiskReadMBs { get; set; }
    public double Score { get; set; }
}

/// <summary>
/// Short synthetic benchmark so before/after runs can be compared on the
/// same machine. It is a consistency check, not a gaming FPS measure:
/// run it twice in a row and the numbers should land close together.
/// </summary>
public static class Benchmark
{
    private static string HistoryFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "Swallow", "benchmark-history.json");

    public static BenchmarkResult Run(Action<string> log)
    {
        log("Benchmark iniciado (cerca de 20 segundos; feche o jogo para comparar justo).");

        var cpuSingle = HashThroughput(threads: 1, seconds: 3);
        log($"CPU 1 núcleo: {cpuSingle:0} MB/s de SHA-256.");
        var cpuMulti = HashThroughput(Environment.ProcessorCount, seconds: 3);
        log($"CPU todos os núcleos ({Environment.ProcessorCount}): {cpuMulti:0} MB/s de SHA-256.");

        var memory = MemoryCopy();
        log($"Cópia de memória: {memory:0.0} GB/s.");

        var (write, read) = DiskIo();
        log($"Disco (arquivo temporário de 256 MB): escrita {write:0} MB/s, leitura {read:0} MB/s.");

        var result = new BenchmarkResult
        {
            CpuSingle = cpuSingle,
            CpuMulti = cpuMulti,
            MemoryCopyGBs = memory,
            DiskWriteMBs = write,
            DiskReadMBs = read,
            // Weighted composite, only meaningful against this same machine.
            Score = cpuSingle * 2 + cpuMulti + memory * 120 + write * 0.5 + read * 0.5,
        };
        log($"Pontuação Swallow: {result.Score:0} (compare só com esta mesma máquina).");

        var history = LoadHistory();
        var previous = history.LastOrDefault();
        if (previous is not null)
        {
            var delta = (result.Score - previous.Score) / previous.Score * 100;
            log($"Anterior ({previous.At:dd/MM HH:mm}): {previous.Score:0} - " +
                $"diferença de {delta:+0.0;-0.0;0}% nesta medição.");
            log("Diferença pequena é ruído normal; rode de novo antes de concluir.");
        }
        history.Add(result);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
            File.WriteAllText(HistoryFile,
                JsonSerializer.Serialize(history, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* history is best effort */ }
        return result;
    }

    public static List<BenchmarkResult> LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryFile))
                return JsonSerializer.Deserialize<List<BenchmarkResult>>(
                    File.ReadAllText(HistoryFile)) ?? new();
        }
        catch { }
        return new();
    }

    private static double HashThroughput(int threads, int seconds)
    {
        var buffer = new byte[1024 * 1024];
        Random.Shared.NextBytes(buffer);
        long totalBytes = 0;
        var stopwatch = Stopwatch.StartNew();
        Parallel.For(0, threads, _ =>
        {
            using var sha = SHA256.Create();
            var local = new byte[buffer.Length];
            buffer.CopyTo(local, 0);
            while (stopwatch.Elapsed.TotalSeconds < seconds)
            {
                sha.ComputeHash(local);
                Interlocked.Add(ref totalBytes, local.Length);
            }
        });
        stopwatch.Stop();
        return totalBytes / 1024.0 / 1024.0 / stopwatch.Elapsed.TotalSeconds;
    }

    private static double MemoryCopy()
    {
        const int size = 256 * 1024 * 1024;
        var source = new byte[size];
        var target = new byte[size];
        Random.Shared.NextBytes(source);
        var stopwatch = Stopwatch.StartNew();
        const int rounds = 8;
        for (var i = 0; i < rounds; i++)
            Buffer.BlockCopy(source, 0, target, 0, size);
        stopwatch.Stop();
        GC.KeepAlive(target);
        return (double)size * rounds / 1024 / 1024 / 1024 / stopwatch.Elapsed.TotalSeconds;
    }

    private static (double WriteMBs, double ReadMBs) DiskIo()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Swallow");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "benchmark.tmp");
        const int size = 256 * 1024 * 1024;
        var buffer = new byte[4 * 1024 * 1024];
        Random.Shared.NextBytes(buffer);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            using (var stream = new FileStream(file, FileMode.Create, FileAccess.Write,
                       FileShare.None, buffer.Length, FileOptions.WriteThrough))
            {
                for (var written = 0; written < size; written += buffer.Length)
                    stream.Write(buffer, 0, buffer.Length);
                stream.Flush(flushToDisk: true);
            }
            stopwatch.Stop();
            var write = size / 1024.0 / 1024.0 / stopwatch.Elapsed.TotalSeconds;

            stopwatch.Restart();
            long readTotal = 0;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                       FileShare.None, buffer.Length, FileOptions.SequentialScan))
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    readTotal += read;
            }
            stopwatch.Stop();
            var readSpeed = readTotal / 1024.0 / 1024.0 / stopwatch.Elapsed.TotalSeconds;
            return (write, readSpeed);
        }
        catch
        {
            return (0, 0);
        }
        finally
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { }
        }
    }
}
