using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace PaddleOCR.MD.Conversion;

public static class SingleInstancePipe
{
    private const string PipeName = "PaddleOCR_MD_BatchQueue_v1";

    public static bool TrySendToExistingInstance(IReadOnlyList<string> paths)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(350);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(JsonSerializer.Serialize(paths));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void StartServer(Action<IReadOnlyList<string>> onPathsReceived, CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(ct);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        var paths = JsonSerializer.Deserialize<List<string>>(line);
                        if (paths is { Count: > 0 })
                        {
                            onPathsReceived(paths);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Keep listener alive on transient pipe errors.
                }
            }
        }, ct);
    }
}
