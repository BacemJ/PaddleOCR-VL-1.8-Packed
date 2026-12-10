using System.IO;
using PaddleOCR.MD.Models;

namespace PaddleOCR.MD.Conversion;

public static class PathMapper
{
    public static List<ConversionTask> BuildTasks(IEnumerable<string> selectedPaths)
    {
        var tasks = new List<ConversionTask>();
        var seenInputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in selectedPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            var fullPath = Path.GetFullPath(rawPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            if (File.Exists(fullPath))
            {
                if (fullPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && seenInputs.Add(fullPath))
                {
                    var outputMd = Path.ChangeExtension(fullPath, ".md");
                    tasks.Add(new ConversionTask(fullPath, outputMd));
                }
            }
            else if (Directory.Exists(fullPath))
            {
                var parent = Path.GetDirectoryName(fullPath);
                var folderName = Path.GetFileName(fullPath);
                if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(folderName))
                    continue;

                var outputRoot = Path.Combine(parent, $"{folderName}-md");
                foreach (var pdf in EnumeratePdfsSkippingMdFolders(fullPath))
                {
                    if (!seenInputs.Add(pdf)) continue;
                    var relative = Path.GetRelativePath(fullPath, pdf);
                    var outputMd = Path.ChangeExtension(Path.Combine(outputRoot, relative), ".md");
                    tasks.Add(new ConversionTask(pdf, outputMd));
                }
            }
        }

        return tasks;
    }

    private static IEnumerable<string> EnumeratePdfsSkippingMdFolders(string rootDir)
    {
        var pending = new Stack<string>();
        pending.Push(rootDir);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current, "*.pdf", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                yield return file;
            }

            try
            {
                foreach (var subDir in Directory.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileName(subDir);
                    if (name.EndsWith("-md", StringComparison.OrdinalIgnoreCase))
                        continue;

                    pending.Push(subDir);
                }
            }
            catch
            {
                // Skip inaccessible subdirectories.
            }
        }
    }
}
