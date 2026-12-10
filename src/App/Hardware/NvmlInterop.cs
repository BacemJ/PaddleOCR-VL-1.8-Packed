using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PaddleOCR.MD.Hardware;

internal static class NvmlInterop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlShutdownDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetCountDelegate(out uint deviceCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexDelegate(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetNameDelegate(IntPtr device, StringBuilder name, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetMemoryInfoDelegate(IntPtr device, out NvmlMemory memory);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetCudaComputeCapabilityDelegate(IntPtr device, out int major, out int minor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlSystemGetCudaDriverVersionV2Delegate(out int cudaDriverVersion);

    public sealed record NvidiaProbeResult(
        bool Found,
        string Name,
        double VramGb,
        int ComputeMajor,
        int ComputeMinor,
        int CudaVersionNumeric);

    public static NvidiaProbeResult Probe()
    {
        IntPtr lib = LoadNvmlLibrary();
        if (lib == IntPtr.Zero)
        {
            return new NvidiaProbeResult(false, string.Empty, 0, 0, 0, 0);
        }

        try
        {
            var init = GetProc<NvmlInitDelegate>(lib, "nvmlInit_v2")
                ?? GetProc<NvmlInitDelegate>(lib, "nvmlInit");
            var shutdown = GetProc<NvmlShutdownDelegate>(lib, "nvmlShutdown");
            var getCount = GetProc<NvmlDeviceGetCountDelegate>(lib, "nvmlDeviceGetCount_v2")
                ?? GetProc<NvmlDeviceGetCountDelegate>(lib, "nvmlDeviceGetCount");
            var getHandle = GetProc<NvmlDeviceGetHandleByIndexDelegate>(lib, "nvmlDeviceGetHandleByIndex_v2")
                ?? GetProc<NvmlDeviceGetHandleByIndexDelegate>(lib, "nvmlDeviceGetHandleByIndex");
            var getName = GetProc<NvmlDeviceGetNameDelegate>(lib, "nvmlDeviceGetName");
            var getMemory = GetProc<NvmlDeviceGetMemoryInfoDelegate>(lib, "nvmlDeviceGetMemoryInfo");
            var getCompute = GetProc<NvmlDeviceGetCudaComputeCapabilityDelegate>(lib, "nvmlDeviceGetCudaComputeCapability");
            var getCudaVer = GetProc<NvmlSystemGetCudaDriverVersionV2Delegate>(lib, "nvmlSystemGetCudaDriverVersion_v2");

            if (init is null || getCount is null || getHandle is null || init() != 0)
            {
                return new NvidiaProbeResult(false, string.Empty, 0, 0, 0, 0);
            }

            try
            {
                if (getCount(out uint count) != 0 || count == 0)
                {
                    return new NvidiaProbeResult(false, string.Empty, 0, 0, 0, 0);
                }

                string bestName = "NVIDIA GPU";
                double bestVramGb = 0;
                int bestMajor = 0;
                int bestMinor = 0;

                for (uint i = 0; i < count; i++)
                {
                    if (getHandle(i, out IntPtr dev) != 0) continue;

                    var sb = new StringBuilder(128);
                    string devName = getName is not null && getName(dev, sb, (uint)sb.Capacity) == 0
                        ? sb.ToString()
                        : "NVIDIA GPU";

                    double vramGb = 0;
                    if (getMemory is not null && getMemory(dev, out var mem) == 0)
                    {
                        vramGb = Math.Round(mem.Total / (1024.0 * 1024.0 * 1024.0), 2);
                    }

                    int major = 0, minor = 0;
                    if (getCompute is not null)
                    {
                        getCompute(dev, out major, out minor);
                    }

                    if (vramGb >= bestVramGb)
                    {
                        bestVramGb = vramGb;
                        bestName = devName;
                        bestMajor = major;
                        bestMinor = minor;
                    }
                }

                int cudaVer = 0;
                getCudaVer?.Invoke(out cudaVer);

                return new NvidiaProbeResult(true, bestName, bestVramGb, bestMajor, bestMinor, cudaVer);
            }
            finally
            {
                shutdown?.Invoke();
            }
        }
        catch
        {
            return new NvidiaProbeResult(false, string.Empty, 0, 0, 0, 0);
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    private static IntPtr LoadNvmlLibrary()
    {
        if (NativeLibrary.TryLoad("nvml.dll", out IntPtr handle))
            return handle;

        var nvsmi = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "NVIDIA Corporation", "NVSMI", "nvml.dll");

        return File.Exists(nvsmi) && NativeLibrary.TryLoad(nvsmi, out handle)
            ? handle
            : IntPtr.Zero;
    }

    private static T? GetProc<T>(IntPtr lib, string name) where T : Delegate =>
        NativeLibrary.TryGetExport(lib, name, out IntPtr ptr)
            ? Marshal.GetDelegateForFunctionPointer<T>(ptr)
            : null;
}
