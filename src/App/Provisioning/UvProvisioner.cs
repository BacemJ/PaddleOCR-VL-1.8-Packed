using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using PaddleOCR.MD.Models;

namespace PaddleOCR.MD.Provisioning;

public sealed class UvProvisioner
{
    private const string UvDownloadUrl =
        "https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-pc-windows-msvc.zip";
    private const string Python312NugetUrl =
        "https://www.nuget.org/api/v2/package/python/3.12.8";

    public async Task InstallOrUpdateAsync(
        InstallPlan plan,
        bool preloadModelWeights,
        IProgress<(int Percent, string Message)> progress,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(AppSettings.AppDataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(AppSettings.UvExePath)!);

        bool useStandardPip = false;

        if (File.Exists(AppSettings.PythonExePath) && !await IsPythonHealthyAsync(AppSettings.PythonExePath, ct))
        {
            progress.Report((8, "Cleaning up incomplete previous environment..."));
            TryDeleteDirectory(AppSettings.EnvRoot);
        }

        if (!File.Exists(AppSettings.PythonExePath))
        {
            progress.Report((5, "Preparing Python environment manager..."));
            try
            {
                await EnsureUvBinaryAsync(ct);
                progress.Report((15, "Installing isolated Python 3.12 runtime..."));
                await RunUvAsync(["python", "install", "3.12", "--no-bin"], progress, 15, ct);

                progress.Report((25, "Creating isolated PaddleOCR-VL environment..."));
                await RunUvAsync(["venv", AppSettings.EnvRoot, "--python", "3.12"], progress, 25, ct);
            }
            catch (InvalidOperationException ex) when (IsMountPointError(ex))
            {
                useStandardPip = true;
                progress.Report((18, "Using direct Python 3.12 setup (bypassing Windows mount restriction)..."));
                var basePython = await DownloadPython312NugetAsync(ct);

                progress.Report((28, "Creating isolated PaddleOCR-VL environment..."));
                TryDeleteDirectory(AppSettings.EnvRoot);
                await RunProcessAsync(
                    basePython,
                    ["-m", "venv", "--copies", AppSettings.EnvRoot],
                    progress,
                    28,
                    ct);
            }
        }
        else
        {
            try
            {
                await EnsureUvBinaryAsync(ct);
            }
            catch
            {
                useStandardPip = true;
            }
        }

        var indexUrl = $"https://www.paddlepaddle.org.cn/packages/stable/{plan.WheelChannel}/";
        progress.Report((35, $"Installing {plan.PackageName} ({plan.WheelChannel})..."));
        await InstallPackagesWithFallbackAsync(
            useStandardPip,
            ["install", "--upgrade", plan.PackageName, "-i", indexUrl],
            progress,
            40,
            ct);

        progress.Report((65, "Installing latest PaddleOCR-VL (paddleocr[doc-parser])..."));
        var ocrPkg = plan.LatestPaddleOcrVersion != "latest" && !string.IsNullOrWhiteSpace(plan.LatestPaddleOcrVersion)
            ? $"paddleocr[doc-parser]=={plan.LatestPaddleOcrVersion}"
            : "paddleocr[doc-parser]";
        await InstallPackagesWithFallbackAsync(
            useStandardPip,
            ["install", "--upgrade", ocrPkg],
            progress,
            70,
            ct);

        progress.Report((82, "Verifying PaddlePaddle & PaddleOCR-VL installation..."));
        var (paddleVer, ocrVer) = await RunSmokeTestAsync(ct);

        if (preloadModelWeights)
        {
            progress.Report((90, "Downloading PaddleOCR-VL model weights for offline use..."));
            await PreloadWeightsAsync(plan.RecommendedDevice, plan.ModelSource, ct);
        }

        var settings = AppSettings.Load();
        settings.IsEngineInstalled = true;
        settings.InstalledPaddleVersion = paddleVer;
        settings.InstalledPaddleOcrVersion = ocrVer;
        settings.InstalledWheelChannel = plan.WheelChannel;
        settings.ModelSource = plan.ModelSource;
        settings.Save();

        progress.Report((100, "PaddleOCR-VL is ready!"));
    }

    private static async Task InstallPackagesWithFallbackAsync(
        bool useStandardPip,
        string[] pipArgs,
        IProgress<(int Percent, string Message)> progress,
        int basePercent,
        CancellationToken ct)
    {
        if (!useStandardPip)
        {
            try
            {
                var uvArgs = new List<string> { "pip", pipArgs[0], "--python", AppSettings.PythonExePath };
                uvArgs.AddRange(pipArgs.Skip(1));
                await RunUvAsync(uvArgs, progress, basePercent, ct);
                return;
            }
            catch (InvalidOperationException ex) when (IsMountPointError(ex))
            {
                // Fall back to standard pip inside the venv.
            }
        }

        var stdArgs = new List<string> { "-m", "pip" };
        stdArgs.AddRange(pipArgs);
        await RunProcessAsync(AppSettings.PythonExePath, stdArgs, progress, basePercent, ct);
    }

    private static bool IsMountPointError(Exception ex) =>
        ex.Message.Contains("448", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("untrusted mount point", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("link directory", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("uv trampoline", StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> IsPythonHealthyAsync(string pythonExe, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                ArgumentList = { "-c", "import sys, pip" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore locked files if any.
        }
    }

    public static async Task<(string PaddleVersion, string PaddleOcrVersion)> RunSmokeTestAsync(CancellationToken ct = default)
    {
        var workerPath = Path.Combine(AppContext.BaseDirectory, "Worker", "worker.py");
        var psi = new ProcessStartInfo
        {
            FileName = AppSettings.PythonExePath,
            ArgumentList = { workerPath, "--smoke-test" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Python worker.");
        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("event", out var ev))
                {
                    var evName = ev.GetString();
                    if (evName == "smoke_ok")
                    {
                        var pVer = doc.RootElement.GetProperty("paddle_version").GetString() ?? "unknown";
                        var oVer = doc.RootElement.GetProperty("paddleocr_version").GetString() ?? "unknown";
                        return (pVer, oVer);
                    }
                    if (evName == "smoke_error")
                    {
                        var msg = doc.RootElement.GetProperty("message").GetString() ?? "Verification failed.";
                        throw new InvalidOperationException(msg);
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore non-JSON diagnostic lines from paddle.utils.run_check().
            }
        }

        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                ? "PaddleOCR-VL smoke test failed."
                : stderr.Trim());
        }

        return ("installed", "installed");
    }

    private static async Task PreloadWeightsAsync(string device, string modelSource, CancellationToken ct)
    {
        var workerPath = Path.Combine(AppContext.BaseDirectory, "Worker", "worker.py");
        var payload = JsonSerializer.Serialize(new
        {
            preload_only = true,
            device,
            pipeline_version = "auto",
            model_source = modelSource
        });

        var psi = new ProcessStartInfo
        {
            FileName = AppSettings.PythonExePath,
            ArgumentList = { workerPath },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to preload model weights.");
        await proc.StandardInput.WriteAsync(payload);
        proc.StandardInput.Close();
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(ct);
            throw new InvalidOperationException($"Model preload failed: {err}");
        }
    }

    private static async Task EnsureUvBinaryAsync(CancellationToken ct)
    {
        if (File.Exists(AppSettings.UvExePath))
            return;

        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "uv.exe");
        if (File.Exists(bundled))
        {
            File.Copy(bundled, AppSettings.UvExePath, overwrite: true);
            return;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        var zipBytes = await http.GetByteArrayAsync(UvDownloadUrl, ct);
        var tempZip = Path.Combine(Path.GetTempPath(), $"uv_{Guid.NewGuid():N}.zip");
        await File.WriteAllBytesAsync(tempZip, zipBytes, ct);
        try
        {
            using var archive = ZipFile.OpenRead(tempZip);
            var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("uv.exe", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("uv.exe not found in downloaded archive.");
            entry.ExtractToFile(AppSettings.UvExePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
        }
    }

    private static async Task<string> DownloadPython312NugetAsync(CancellationToken ct)
    {
        var pythonRoot = Path.Combine(AppSettings.AppDataRoot, "python312");
        var pythonExe = Path.Combine(pythonRoot, "python.exe");
        if (File.Exists(pythonExe))
            return pythonExe;

        Directory.CreateDirectory(pythonRoot);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var pkgBytes = await http.GetByteArrayAsync(Python312NugetUrl, ct);
        var tempZip = Path.Combine(Path.GetTempPath(), $"py312_{Guid.NewGuid():N}.zip");
        await File.WriteAllBytesAsync(tempZip, pkgBytes, ct);
        try
        {
            using var archive = ZipFile.OpenRead(tempZip);
            foreach (var entry in archive.Entries)
            {
                if (!entry.FullName.StartsWith("tools/", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrEmpty(entry.Name))
                {
                    continue;
                }

                var relPath = entry.FullName["tools/".Length..].Replace('/', Path.DirectorySeparatorChar);
                var destPath = Path.Combine(pythonRoot, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
        }

        if (!File.Exists(pythonExe))
            throw new InvalidOperationException("Failed to extract Python 3.12 runtime.");

        return pythonExe;
    }

    private static async Task RunUvAsync(
        IEnumerable<string> args,
        IProgress<(int Percent, string Message)> progress,
        int basePercent,
        CancellationToken ct)
    {
        var uvPythonDir = Path.Combine(AppSettings.AppDataRoot, "uv-python");
        var uvCacheDir = Path.Combine(AppSettings.AppDataRoot, "uv-cache");
        Directory.CreateDirectory(uvPythonDir);
        Directory.CreateDirectory(uvCacheDir);

        var envVars = new Dictionary<string, string>
        {
            ["UV_PYTHON_INSTALL_DIR"] = uvPythonDir,
            ["UV_CACHE_DIR"] = uvCacheDir,
            ["UV_LINK_MODE"] = "copy",
            ["UV_PYTHON_INSTALL_BIN"] = "0"
        };

        await RunProcessAsync(AppSettings.UvExePath, args, progress, basePercent, ct, envVars);
    }

    private static async Task RunProcessAsync(
        string fileName,
        IEnumerable<string> args,
        IProgress<(int Percent, string Message)> progress,
        int basePercent,
        CancellationToken ct,
        IReadOnlyDictionary<string, string>? envVars = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (envVars is not null)
        {
            foreach (var kv in envVars)
            {
                psi.Environment[kv.Key] = kv.Value;
            }
        }
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {Path.GetFileName(fileName)}.");
        var errBuffer = new List<string>();

        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                progress.Report((basePercent, e.Data.Trim()));
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                errBuffer.Add(e.Data.Trim());
        };

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
        {
            var tail = string.Join(Environment.NewLine, errBuffer.TakeLast(10));
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} failed (exit {proc.ExitCode}): {tail}");
        }
    }
}
