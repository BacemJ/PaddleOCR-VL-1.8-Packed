using System.IO;
using PaddleOCR.MD.Conversion;
using PaddleOCR.MD.Hardware;
using PaddleOCR.MD.Models;
using Xunit;

namespace PaddleOCR.MD.Tests;

public class CoreLogicTests
{
    [Fact]
    public void BuildTasks_SinglePdf_OutputsSiblingMd()
    {
        var tempDir = Directory.CreateTempSubdirectory("pocr_single_");
        try
        {
            var pdfPath = Path.Combine(tempDir.FullName, "report.pdf");
            File.WriteAllText(pdfPath, "dummy");

            var tasks = PathMapper.BuildTasks([pdfPath]);

            Assert.Single(tasks);
            Assert.Equal(pdfPath, tasks[0].InputPdf);
            Assert.Equal(Path.Combine(tempDir.FullName, "report.md"), tasks[0].OutputMd);
        }
        finally
        {
            tempDir.Delete(true);
        }
    }

    [Fact]
    public void BuildTasks_Folder_MirrorsSubfoldersRecursivelyWithoutInnerMdSuffix()
    {
        var tempRoot = Directory.CreateTempSubdirectory("pocr_folder_");
        try
        {
            var invoices = Path.Combine(tempRoot.FullName, "Invoices");
            var nested = Path.Combine(invoices, "2026", "Q1");
            var ignoredMdFolder = Path.Combine(invoices, "Old-md");
            Directory.CreateDirectory(nested);
            Directory.CreateDirectory(ignoredMdFolder);

            var topPdf = Path.Combine(invoices, "cover.pdf");
            var nestedPdf = Path.Combine(nested, "inv01.pdf");
            var ignoredPdf = Path.Combine(ignoredMdFolder, "skip.pdf");
            File.WriteAllText(topPdf, "dummy");
            File.WriteAllText(nestedPdf, "dummy");
            File.WriteAllText(ignoredPdf, "dummy");

            var tasks = PathMapper.BuildTasks([invoices]);

            Assert.Equal(2, tasks.Count);
            var expectedRoot = Path.Combine(tempRoot.FullName, "Invoices-md");
            Assert.Contains(tasks, t =>
                t.InputPdf == topPdf &&
                t.OutputMd == Path.Combine(expectedRoot, "cover.md"));
            Assert.Contains(tasks, t =>
                t.InputPdf == nestedPdf &&
                t.OutputMd == Path.Combine(expectedRoot, "2026", "Q1", "inv01.md"));
        }
        finally
        {
            tempRoot.Delete(true);
        }
    }

    [Fact]
    public void BuildInstallPlan_SelectsHighestCompatibleCudaWheelAndPaddleOcrVl()
    {
        var hw = new HardwareProfile(
            Is64BitWindows: true,
            HasAvx: true,
            HasAvx2: true,
            LogicalCores: 16,
            TotalRamGb: 32,
            FreeDiskGb: 100,
            HasVcRedist: true,
            HasNvidiaGpu: true,
            GpuName: "NVIDIA GeForce RTX 4070",
            VramGb: 12.0,
            ComputeMajor: 8,
            ComputeMinor: 9,
            MaxCudaVersionNumeric: 12090);

        var plan = HardwareDetector.BuildInstallPlan(
            hw,
            ["cu130", "cu129", "cu126", "cu118", "cpu"],
            "3.7.0",
            "huggingface");

        Assert.True(plan.CanInstall);
        Assert.Equal("paddlepaddle-gpu", plan.PackageName);
        Assert.Equal("cu129", plan.WheelChannel);
        Assert.Equal("gpu:0", plan.RecommendedDevice);
    }

    [Fact]
    public void BuildInstallPlan_NoNvidiaGpu_UsesCpuPaddleOcrVl()
    {
        var hw = new HardwareProfile(
            Is64BitWindows: true,
            HasAvx: true,
            HasAvx2: true,
            LogicalCores: 8,
            TotalRamGb: 16,
            FreeDiskGb: 80,
            HasVcRedist: true,
            HasNvidiaGpu: false,
            GpuName: "Intel(R) Iris(R) Xe Graphics",
            VramGb: 0,
            ComputeMajor: 0,
            ComputeMinor: 0,
            MaxCudaVersionNumeric: 0);

        var plan = HardwareDetector.BuildInstallPlan(
            hw,
            ["cu129", "cu126", "cpu"],
            "3.7.0",
            "huggingface");

        Assert.True(plan.CanInstall);
        Assert.Equal("paddlepaddle", plan.PackageName);
        Assert.Equal("cpu", plan.WheelChannel);
        Assert.Equal("cpu", plan.RecommendedDevice);
    }
}
