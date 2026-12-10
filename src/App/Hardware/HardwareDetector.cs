using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using PaddleOCR.MD.Models;

namespace PaddleOCR.MD.Hardware;

public static class HardwareDetector
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    public static HardwareProfile Detect()
    {
        bool is64Bit = Environment.Is64BitOperatingSystem;
        bool hasAvx = Avx.IsSupported;
        bool hasAvx2 = Avx2.IsSupported;
        int cores = Environment.ProcessorCount;
        double ramGb = GetTotalRamGb();
        double freeDiskGb = GetFreeDiskGb(AppSettings.AppDataRoot);
        bool hasVcRedist = File.Exists(Path.Combine(Environment.SystemDirectory, "vcruntime140_1.dll"));

        var nvml = NvmlInterop.Probe();
        string gpuName = nvml.Found ? nvml.Name : GetFallbackDisplayAdapterName();

        return new HardwareProfile(
            Is64BitWindows: is64Bit,
            HasAvx: hasAvx,
            HasAvx2: hasAvx2,
            LogicalCores: cores,
            TotalRamGb: ramGb,
            FreeDiskGb: freeDiskGb,
            HasVcRedist: hasVcRedist,
            HasNvidiaGpu: nvml.Found,
            GpuName: gpuName,
            VramGb: nvml.VramGb,
            ComputeMajor: nvml.ComputeMajor,
            ComputeMinor: nvml.ComputeMinor,
            MaxCudaVersionNumeric: nvml.CudaVersionNumeric);
    }

    /// <summary>
    /// Pure decision engine mapping a hardware profile + live available Paddle wheel channels
    /// into an installation plan that always uses PaddleOCRVL.
    /// </summary>
    public static InstallPlan BuildInstallPlan(
        HardwareProfile hw,
        IReadOnlyCollection<string> availableWheelChannels,
        string latestPaddleOcrVersion,
        string bestModelSource)
    {
        if (!hw.Is64BitWindows)
        {
            return new InstallPlan(
                false,
                "A 64-bit version of Windows 11 is required.",
                "cpu", "paddlepaddle", "cpu",
                latestPaddleOcrVersion, bestModelSource,
                "Unsupported Operating System",
                "PaddleOCR-VL requires 64-bit Windows.");
        }

        if (!hw.HasAvx)
        {
            return new InstallPlan(
                false,
                "Your CPU does not support AVX instructions required by PaddlePaddle.",
                "cpu", "paddlepaddle", "cpu",
                latestPaddleOcrVersion, bestModelSource,
                "CPU Compatibility Issue",
                "PaddlePaddle on Windows requires a processor with AVX support.");
        }

        double minDisk = hw.HasNvidiaGpu ? 10.0 : 5.0;
        if (hw.FreeDiskGb < minDisk)
        {
            return new InstallPlan(
                false,
                $"At least {minDisk:0} GB of free disk space is needed (found {hw.FreeDiskGb:0.1} GB).",
                "cpu", "paddlepaddle", "cpu",
                latestPaddleOcrVersion, bestModelSource,
                "Insufficient Disk Space",
                $"Please free up space on your system drive (need {minDisk:0} GB).");
        }

        string? cudaChannel = SelectBestCudaChannel(hw, availableWheelChannels);
        if (cudaChannel is not null)
        {
            string vramNote = hw.VramGb < 6.0
                ? $" ({hw.VramGb:0.1} GB VRAM — will automatically fall back to CPU on very dense pages if needed)"
                : $" ({hw.VramGb:0.1} GB VRAM)";

            return new InstallPlan(
                true,
                string.Empty,
                cudaChannel,
                "paddlepaddle-gpu",
                "gpu:0",
                latestPaddleOcrVersion,
                bestModelSource,
                $"NVIDIA GPU Mode ({hw.GpuName})",
                $"Installs PaddleOCR-VL ({latestPaddleOcrVersion}) with GPU acceleration ({cudaChannel}){vramNote}.");
        }

        string gpuReason = hw.HasNvidiaGpu
            ? "Your NVIDIA driver or GPU compute capability is below CUDA 11.8 requirements, so CPU mode will be used."
            : $"No NVIDIA CUDA GPU detected ({hw.GpuName}).";

        return new InstallPlan(
            true,
            string.Empty,
            "cpu",
            "paddlepaddle",
            "cpu",
            latestPaddleOcrVersion,
            bestModelSource,
            "CPU Mode (PaddleOCR-VL)",
            $"{gpuReason} Installs PaddleOCR-VL ({latestPaddleOcrVersion}) for your {hw.LogicalCores}-thread CPU (slower than GPU, but full PaddleOCR-VL accuracy).");
    }

    private static string? SelectBestCudaChannel(HardwareProfile hw, IReadOnlyCollection<string> available)
    {
        if (!hw.HasNvidiaGpu || hw.VramGb < 3.5 || hw.ComputeMajor < 6)
            return null;

        // NVML reports CUDA version as major*1000 + minor*10 (e.g. 12.6 => 12060).
        (string Channel, int MinCuda)[] candidates =
        [
            ("cu130", 13000),
            ("cu129", 12090),
            ("cu128", 12080),
            ("cu126", 12060),
            ("cu118", 11080)
        ];

        foreach (var (channel, minCuda) in candidates)
        {
            if (hw.MaxCudaVersionNumeric >= minCuda &&
                available.Contains(channel, StringComparer.OrdinalIgnoreCase))
            {
                return channel;
            }
        }

        return null;
    }

    private static double GetTotalRamGb()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status)
            ? Math.Round(status.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 1)
            : 8.0;
    }

    private static double GetFreeDiskGb(string targetPath)
    {
        try
        {
            var root = Path.GetPathRoot(targetPath) ?? "C:\\";
            var drive = new DriveInfo(root);
            return Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1);
        }
        catch
        {
            return 50.0;
        }
    }

    private static string GetFallbackDisplayAdapterName()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
        }
        catch
        {
            // Ignore WMI failures.
        }

        return "Integrated / Standard Display Adapter";
    }
}
