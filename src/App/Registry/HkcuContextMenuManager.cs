using Microsoft.Win32;

namespace PaddleOCR.MD.Registry;

public static class HkcuContextMenuManager
{
    private const string VerbKeyName = "PaddleOCRToMarkdown";
    private const string PdfShellPath = @"Software\Classes\SystemFileAssociations\.pdf\shell\" + VerbKeyName;
    private const string DirShellPath = @"Software\Classes\Directory\shell\" + VerbKeyName;
    private const string DirBgShellPath = @"Software\Classes\Directory\Background\shell\" + VerbKeyName;
    private const string Win11ClassicMenuClsid = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

    public static void Register(string exePath)
    {
        string iconValue = $"\"{exePath}\",0";

        WriteVerb(
            PdfShellPath,
            menuTitle: "Convert to Markdown (PaddleOCR-VL)",
            iconValue: iconValue,
            command: $"\"{exePath}\" \"%1\"",
            multiSelectModel: "Player");

        WriteVerb(
            DirShellPath,
            menuTitle: "Convert PDFs to Markdown (-md)",
            iconValue: iconValue,
            command: $"\"{exePath}\" \"%1\"");

        WriteVerb(
            DirBgShellPath,
            menuTitle: "Convert PDFs in this folder to Markdown (-md)",
            iconValue: iconValue,
            command: $"\"{exePath}\" \"%V\"");
    }

    public static void Unregister()
    {
        DeleteTree(PdfShellPath);
        DeleteTree(DirShellPath);
        DeleteTree(DirBgShellPath);
    }

    public static bool IsRegistered()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PdfShellPath);
        return key is not null;
    }

    public static bool IsClassicContextMenuEnabled()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Win11ClassicMenuClsid + @"\InprocServer32");
        return key is not null;
    }

    public static void SetClassicContextMenuEnabled(bool enabled)
    {
        if (enabled)
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Win11ClassicMenuClsid + @"\InprocServer32");
            key.SetValue(string.Empty, string.Empty, RegistryValueKind.String);
        }
        else
        {
            DeleteTree(Win11ClassicMenuClsid);
        }
    }

    private static void WriteVerb(
        string subKeyPath,
        string menuTitle,
        string iconValue,
        string command,
        string? multiSelectModel = null)
    {
        using var verbKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(subKeyPath);
        verbKey.SetValue(string.Empty, menuTitle, RegistryValueKind.String);
        verbKey.SetValue("Icon", iconValue, RegistryValueKind.String);
        if (!string.IsNullOrEmpty(multiSelectModel))
        {
            verbKey.SetValue("MultiSelectModel", multiSelectModel, RegistryValueKind.String);
        }

        using var cmdKey = verbKey.CreateSubKey("command");
        cmdKey.SetValue(string.Empty, command, RegistryValueKind.String);
    }

    private static void DeleteTree(string subKeyPath)
    {
        try
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // Ignore missing or locked keys during cleanup.
        }
    }
}
