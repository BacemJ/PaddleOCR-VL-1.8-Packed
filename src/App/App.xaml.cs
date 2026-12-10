using System.Windows;
using PaddleOCR.MD.Conversion;
using PaddleOCR.MD.Models;
using PaddleOCR.MD.Registry;
using PaddleOCR.MD.UI;

namespace PaddleOCR.MD;

public partial class App : Application
{
    private CancellationTokenSource? _pipeCts;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;
        if (args.Contains("--register-menu", StringComparer.OrdinalIgnoreCase))
        {
            if (Environment.ProcessPath is { } exe)
                HkcuContextMenuManager.Register(exe);
            Shutdown(0);
            return;
        }

        if (args.Contains("--unregister-menu", StringComparer.OrdinalIgnoreCase))
        {
            HkcuContextMenuManager.Unregister();
            HkcuContextMenuManager.SetClassicContextMenuEnabled(false);
            Shutdown(0);
            return;
        }

        var settings = AppSettings.Load();
        if (args.Contains("--setup", StringComparer.OrdinalIgnoreCase))
        {
            var wizard = new SetupWizardWindow();
            MainWindow = wizard;
            wizard.Show();
            return;
        }

        if (args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            var win = new SettingsWindow();
            MainWindow = win;
            win.Show();
            return;
        }

        var inputPaths = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        if (inputPaths.Count == 0)
        {
            Window initialWindow = settings.IsEngineInstalled
                ? new SettingsWindow()
                : new SetupWizardWindow();
            MainWindow = initialWindow;
            initialWindow.Show();
            return;
        }

        if (SingleInstancePipe.TrySendToExistingInstance(inputPaths))
        {
            Shutdown(0);
            return;
        }

        if (!settings.IsEngineInstalled)
        {
            var wizard = new SetupWizardWindow();
            if (wizard.ShowDialog() != true || !wizard.InstallSucceeded)
            {
                Shutdown(0);
                return;
            }
        }

        var tasks = PathMapper.BuildTasks(inputPaths);
        var progressWindow = new ProgressWindow(tasks);
        _pipeCts = new CancellationTokenSource();
        SingleInstancePipe.StartServer(paths => progressWindow.AppendPaths(paths), _pipeCts.Token);
        progressWindow.Closed += (_, _) => _pipeCts.Cancel();

        MainWindow = progressWindow;
        progressWindow.Show();
    }
}
