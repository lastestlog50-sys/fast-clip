using System.Diagnostics;
using System.Text;

namespace FastClip;

public sealed class Recorder : IDisposable
{
    private Process? _process;
    private readonly StringBuilder _stderr = new();
    private readonly object _lock = new();

    public bool IsRecording => _process is { HasExited: false };
    public string? CurrentFilePath { get; private set; }
    public string ClipsDirectory { get; }

    public Recorder()
    {
        ClipsDirectory = Path.Combine(AppContext.BaseDirectory, "clips");
        try
        {
            Directory.CreateDirectory(ClipsDirectory);
        }
        catch
        {
            ClipsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                "FastClip");
            Directory.CreateDirectory(ClipsDirectory);
        }
    }

    public static string? FindFfmpeg()
    {
        // 1. Next to the executable
        var local = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        if (File.Exists(local)) return local;

        // 2. PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir, "ffmpeg.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch
                {
                    // Skip invalid PATH entries.
                }
            }
        }

        // 3. WinGet package directory
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var wingetPkgs = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(wingetPkgs))
            {
                foreach (var pkgDir in Directory.EnumerateDirectories(wingetPkgs, "*FFmpeg*"))
                {
                    var match = Directory.EnumerateFiles(pkgDir, "ffmpeg.exe", SearchOption.AllDirectories)
                        .FirstOrDefault();
                    if (match is not null) return match;
                }
            }
        }
        catch
        {
            // Ignore IO errors while scanning WinGet directory.
        }

        // 4. Common install paths
        string[] common =
        [
            @"C:\ffmpeg\bin\ffmpeg.exe",
            @"C:\Program Files\ffmpeg\bin\ffmpeg.exe",
            @"C:\tools\ffmpeg\bin\ffmpeg.exe"
        ];
        return common.FirstOrDefault(File.Exists);
    }

    public void Start(Rectangle captureBounds, int fps)
    {
        if (IsRecording)
            throw new InvalidOperationException("Запись уже запущена.");

        var ffmpegPath = FindFfmpeg()
            ?? throw new FileNotFoundException(
                "Не найден ffmpeg.exe. Установите FFmpeg (например: winget install Gyan.FFmpeg) или положите ffmpeg.exe рядом с FastClip.exe.");

        Directory.CreateDirectory(ClipsDirectory);
        var fileName = $"clip_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
        var outputPath = Path.Combine(ClipsDirectory, fileName);

        var width = Math.Max(2, captureBounds.Width);
        var height = Math.Max(2, captureBounds.Height);
        var args =
            $"-hide_banner -loglevel error -y " +
            $"-f gdigrab -framerate {fps} -draw_mouse 1 " +
            $"-offset_x {captureBounds.X} -offset_y {captureBounds.Y} " +
            $"-video_size {width}x{height} -i desktop " +
            $"-vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" " +
            $"-c:v libx264 -preset ultrafast -tune zerolatency -crf 23 -pix_fmt yuv420p " +
            $"-movflags +faststart \"{outputPath}\"";

        lock (_lock)
        {
            _stderr.Clear();
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        var process = new Process { StartInfo = psi };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (_lock)
            {
                if (_stderr.Length < 4096)
                    _stderr.AppendLine(e.Data);
            }
        };

        if (!process.Start())
            throw new InvalidOperationException("Не удалось запустить ffmpeg.");

        process.BeginErrorReadLine();
        CurrentFilePath = outputPath;
        _process = process;

        // Give ffmpeg a brief moment to fail fast on bad parameters.
        if (process.WaitForExit(250))
        {
            var err = GetLastError();
            CleanupProcess();
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(err) ? "FFmpeg завершился сразу после запуска." : err);
        }
    }

    public async Task<string> StopAsync()
    {
        var process = _process;
        var outputPath = CurrentFilePath;
        if (process is null || outputPath is null)
            throw new InvalidOperationException("Запись не активна.");

        try
        {
            if (!process.HasExited)
            {
                try
                {
                    await process.StandardInput.WriteAsync("q");
                    await process.StandardInput.FlushAsync();
                    process.StandardInput.Close();
                }
                catch
                {
                    // Process may already be closing.
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await process.WaitForExitAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }
            }
        }
        finally
        {
            CleanupProcess();
        }

        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
        {
            var err = GetLastError();
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(err) ? "Файл записи пуст или не создан." : err);
        }

        return outputPath;
    }

    private string GetLastError()
    {
        lock (_lock)
        {
            return _stderr.ToString().Trim();
        }
    }

    private void CleanupProcess()
    {
        if (_process is not null)
        {
            try { _process.Dispose(); } catch { }
            _process = null;
        }
    }

    public void Dispose()
    {
        if (_process is { HasExited: false })
        {
            try
            {
                _process.StandardInput.Write("q");
                _process.StandardInput.Flush();
                _process.StandardInput.Close();
                if (!_process.WaitForExit(2000))
                    _process.Kill(entireProcessTree: true);
            }
            catch
            {
                try { _process.Kill(entireProcessTree: true); } catch { }
            }
        }
        CleanupProcess();
    }
}
