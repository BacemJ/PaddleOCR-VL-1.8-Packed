using System.Net.Http;
using System.Text.Json;

namespace PaddleOCR.MD.Provisioning;

public static class PaddleIndexResolver
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    private static readonly string[] CandidateChannels = ["cu130", "cu129", "cu128", "cu126", "cu118", "cpu"];

    public static async Task<string> GetLatestPaddleOcrVersionAsync(CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync("https://pypi.org/pypi/paddleocr/json", ct);
            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("info", out var info) &&
                info.TryGetProperty("version", out var versionProp))
            {
                return versionProp.GetString() ?? "latest";
            }
        }
        catch
        {
            // Fall back to installing unpinned latest if metadata probe fails.
        }

        return "latest";
    }

    public static async Task<IReadOnlyList<string>> ProbeAvailableWheelChannelsAsync(CancellationToken ct = default)
    {
        var tasks = CandidateChannels.Select(async ch =>
        {
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Head,
                    $"https://www.paddlepaddle.org.cn/packages/stable/{ch}/");
                using var resp = await Http.SendAsync(req, ct);
                return resp.IsSuccessStatusCode ? ch : null;
            }
            catch
            {
                return null;
            }
        });

        var results = await Task.WhenAll(tasks);
        var available = results.Where(x => x is not null).Cast<string>().ToList();
        return available.Count > 0 ? available : ["cu129", "cu126", "cu118", "cpu"];
    }

    public static async Task<string> DetectBestModelSourceAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, "https://huggingface.co");
            using var resp = await Http.SendAsync(req, ct);
            if ((int)resp.StatusCode < 500)
            {
                return "huggingface";
            }
        }
        catch
        {
            // HuggingFace unreachable; fall back to ModelScope/BOS.
        }

        return "modelscope";
    }
}
