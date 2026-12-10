using System.Diagnostics;
using System.IO;
using System.Windows;
using PaddleOCR.MD.Conversion;
using PaddleOCR.MD.Hardware;
using PaddleOCR.MD.Models;

namespace PaddleOCR.MD.UI;

public partial class ProgressWindow : Window
{
    private readonly List<ConversionTask> _tasks;
    private readonly CancellationTokenSource _cts = new();
    private string? _lastOutputFolder;
    private bool _isCompleted;

    public ProgressWindow(List<ConversionTask> initialTasks)
    {
        InitializeComponent();
        _tasks = initialTasks;
        Loaded += ProgressWindow_Loaded;
        Closed += (_, _) => _cts.Cancel();
    }

    public void AppendPaths(IEnumerable<string> additionalPaths)
    {
        Dispatcher.Invoke(() =>
        {
            var newTasks = PathMapper.BuildTasks(additionalPaths);
            if (newTasks.Count > 0)
            {
                LogListBox.Items.Add($"Queued {newTasks.Count} additional PDF(s).");
            }
        });
    }

    private async void ProgressWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_tasks.Count == 0)
        {
            HeaderText.Text = "No PDF files found";
            CurrentFileText.Text = "No .pdf files were found in the selected location.";
            MarkCompleted();
            return;
        }

        _lastOutputFolder = Path.GetDirectoryName(_tasks[0].OutputMd);
        BatchProgressBar.Maximum = _tasks.Count;

        var settings = AppSettings.Load();
        string device = ResolveDevice(settings);

        try
        {
            var runner = new WorkerRunner();
            await runner.RunBatchAsync(_tasks, settings, device, ev =>
            {
                Dispatcher.Invoke(() => HandleWorkerEvent(ev));
            }, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            HeaderText.Text = "Conversion cancelled";
            CurrentFileText.Text = "Any completed .md files were saved.";
            MarkCompleted();
        }
        catch (Exception ex)
        {
            HeaderText.Text = "Conversion error";
            CurrentFileText.Text = ex.Message;
            LogListBox.Items.Add($"Error: {ex.Message}");
            MarkCompleted();
        }
    }

    private void HandleWorkerEvent(WorkerEvent ev)
    {
        switch (ev.EventType)
        {
            case "loading_model":
                HeaderText.Text = "Loading PaddleOCR-VL...";
                CurrentFileText.Text = "Initializing document vision model (first load takes a few seconds)...";
                break;

            case "model_ready":
                HeaderText.Text = $"Converting {_tasks.Count} PDF(s)...";
                break;

            case "file_started":
                HeaderText.Text = $"Converting {ev.Index} of {ev.Total}...";
                CurrentFileText.Text = Path.GetFileName(ev.InputPdf) ?? string.Empty;
                break;

            case "file_done":
                BatchProgressBar.Value = ev.Index;
                _lastOutputFolder = Path.GetDirectoryName(ev.OutputMd);
                LogListBox.Items.Add($"[OK] {Path.GetFileName(ev.OutputMd)}");
                break;

            case "file_skipped":
                BatchProgressBar.Value = ev.Index;
                LogListBox.Items.Add($"[Skipped] {Path.GetFileName(ev.OutputMd)} (already exists)");
                break;

            case "file_error":
                BatchProgressBar.Value = ev.Index;
                LogListBox.Items.Add($"[Failed] {Path.GetFileName(ev.InputPdf)}: {ev.Message}");
                break;

            case "warning":
                if (!string.IsNullOrWhiteSpace(ev.Message))
                    LogListBox.Items.Add($"[Notice] {ev.Message}");
                break;

            case "batch_done":
                HeaderText.Text = $"Finished: {ev.Converted} converted, {ev.Skipped} skipped, {ev.Failed} failed";
                CurrentFileText.Text = "All tasks complete.";
                MarkCompleted();
                break;
        }
    }

    private void MarkCompleted()
    {
        _isCompleted = true;
        ActionButton.Content = "Close";
        if (!string.IsNullOrEmpty(_lastOutputFolder) && Directory.Exists(_lastOutputFolder))
        {
            OpenOutputButton.Visibility = Visibility.Visible;
        }
    }

    private static string ResolveDevice(AppSettings settings)
    {
        if (settings.DevicePreference == DevicePreference.ForceCpu)
            return "cpu";
        if (settings.DevicePreference == DevicePreference.ForceGpu)
            return "gpu:0";

        var hw = HardwareDetector.Detect();
        return hw.HasNvidiaGpu && settings.InstalledWheelChannel != "cpu" ? "gpu:0" : "cpu";
    }

    private void OpenOutputButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastOutputFolder) && Directory.Exists(_lastOutputFolder))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_lastOutputFolder}\"") { UseShellExecute = true });
        }
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isCompleted)
        {
            Close();
            return;
        }

        _cts.Cancel();
        ActionButton.IsEnabled = false;
    }
}
