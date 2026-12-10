using System.Diagnostics;
using System.IO;
using System.Text.Json;
using PaddleOCR.MD.Models;

namespace PaddleOCR.MD.Conversion;

public sealed record WorkerEvent(
    string EventType,
    int Index,
    int Total,
    string? InputPdf,
    string? OutputMd,
    string? Message,
    string? Reason,
    int Converted,
    int Skipped,
    int Failed);

public sealed class WorkerRunner
{
    public async Task RunBatchAsync(
        IReadOnlyList<ConversionTask> tasks,
        AppSettings settings,
        string resolvedDevice,
        Action<WorkerEvent> onEvent,
        CancellationToken ct)
    {
        var workerPath = Path.Combine(AppContext.BaseDirectory, "Worker", "worker.py");
        if (!File.Exists(AppSettings.PythonExePath))
        {
            throw new InvalidOperationException("PaddleOCR-VL runtime is not installed yet.");
        }

        var jobPayload = JsonSerializer.Serialize(new
        {
            tasks = tasks.Select(t => new { input_pdf = t.InputPdf, output_md = t.OutputMd }),
            device = resolvedDevice,
            pipeline_version = settings.PipelineVersion,
            collision_policy = settings.CollisionPolicy.ToString().ToLowerInvariant(),
            cpu_threads = settings.CpuThreads,
            model_source = settings.ModelSource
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

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start OCR worker.");
        using var reg = ct.Register(() =>
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore race on exit.
            }
        });

        await proc.StandardInput.WriteAsync(jobPayload);
        proc.StandardInput.Close();

        var errLines = new List<string>();
        var stderrTask = Task.Run(async () =>
        {
            while (await proc.StandardError.ReadLineAsync(ct) is { } errLine)
            {
                if (!string.IsNullOrWhiteSpace(errLine))
                    errLines.Add(errLine);
            }
        }, ct);

        while (await proc.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (TryParseEvent(line, out var parsed))
            {
                onEvent(parsed!);
            }
        }

        await proc.WaitForExitAsync(ct);
        await stderrTask;

        if (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }

        if (proc.ExitCode != 0 && proc.ExitCode != 2)
        {
            var tail = string.Join(Environment.NewLine, errLines.TakeLast(8));
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(tail)
                ? $"OCR worker exited with code {proc.ExitCode}."
                : tail);
        }
    }

    private static bool TryParseEvent(string jsonLine, out WorkerEvent? parsed)
    {
        parsed = null;
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;
            if (!root.TryGetProperty("event", out var evProp))
                return false;

            parsed = new WorkerEvent(
                EventType: evProp.GetString() ?? string.Empty,
                Index: root.TryGetProperty("index", out var i) ? i.GetInt32() : 0,
                Total: root.TryGetProperty("total", out var t) ? t.GetInt32() : 0,
                InputPdf: root.TryGetProperty("input_pdf", out var ip) ? ip.GetString() : null,
                OutputMd: root.TryGetProperty("output_md", out var om) ? om.GetString() : null,
                Message: root.TryGetProperty("message", out var msg) ? msg.GetString() : null,
                Reason: root.TryGetProperty("reason", out var r) ? r.GetString() : null,
                Converted: root.TryGetProperty("converted", out var c) ? c.GetInt32() : 0,
                Skipped: root.TryGetProperty("skipped", out var s) ? s.GetInt32() : 0,
                Failed: root.TryGetProperty("failed", out var f) ? f.GetInt32() : 0);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
