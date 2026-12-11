using System.IO;
using System.Text.Json;

namespace PaddleOCR.MD.Models;

public enum CollisionPolicy
{
    Skip,
    Overwrite,
    Rename
}

public enum DevicePreference
{
    Auto,
    ForceGpu,
    ForceCpu
}

public sealed class AppSettings
{
    public bool IsEngineInstalled { get; set; }
    public string InstalledPaddleVersion { get; set; } = string.Empty;
    public string InstalledPaddleOcrVersion { get; set; } = string.Empty;
    public string InstalledWheelChannel { get; set; } = "cpu";
    public string PipelineVersion { get; set; } = "auto";
    public DevicePreference DevicePreference { get; set; } = DevicePreference.Auto;
    public int CpuThreads { get; set; } = Math.Max(2, Environment.ProcessorCount / 2);
    public CollisionPolicy CollisionPolicy { get; set; } = CollisionPolicy.Rename;
    public string ModelSource { get; set; } = "auto";

    public static string AppDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PaddleOCR-MD");

    public static string EnvRoot => Path.Combine(AppDataRoot, "env");
    public static string PythonExePath => Path.Combine(EnvRoot, "Scripts", "python.exe");
    public static string UvExePath => Path.Combine(AppDataRoot, "tools", "uv.exe");
    public static string SettingsFilePath => Path.Combine(AppDataRoot, "settings.json");
    public static string LogsDir => Path.Combine(AppDataRoot, "logs");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            // Fall back to defaults if settings file is unreadable.
        }

        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(AppDataRoot);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsFilePath, json);
    }
}

public sealed record HardwareProfile(
    bool Is64BitWindows,
    bool HasAvx,
    bool HasAvx2,
    int LogicalCores,
    double TotalRamGb,
    double FreeDiskGb,
    bool HasVcRedist,
    bool HasNvidiaGpu,
    string GpuName,
    double VramGb,
    int ComputeMajor,
    int ComputeMinor,
    int MaxCudaVersionNumeric);

public sealed record InstallPlan(
    bool CanInstall,
    string BlockReason,
    string WheelChannel,
    string PackageName,
    string RecommendedDevice,
    string LatestPaddleOcrVersion,
    string ModelSource,
    string SummaryTitle,
    string SummaryDetail);

public sealed record ConversionTask(string InputPdf, string OutputMd);
