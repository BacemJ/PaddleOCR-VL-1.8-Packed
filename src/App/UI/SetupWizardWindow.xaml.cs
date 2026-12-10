using System.Windows;
using PaddleOCR.MD.Hardware;
using PaddleOCR.MD.Models;
using PaddleOCR.MD.Provisioning;
using PaddleOCR.MD.Registry;

namespace PaddleOCR.MD.UI;

public partial class SetupWizardWindow : Window
{
    private InstallPlan? _plan;
    private CancellationTokenSource? _cts;

    public bool InstallSucceeded { get; private set; }

    public SetupWizardWindow()
    {
        InitializeComponent();
        Loaded += SetupWizardWindow_Loaded;
    }

    private async void SetupWizardWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var hw = await Task.Run(HardwareDetector.Detect);
            if (!hw.HasVcRedist)
            {
                VcRedistWarningText.Visibility = Visibility.Visible;
            }

            var latestVerTask = PaddleIndexResolver.GetLatestPaddleOcrVersionAsync();
            var channelsTask = PaddleIndexResolver.ProbeAvailableWheelChannelsAsync();
            var modelSrcTask = PaddleIndexResolver.DetectBestModelSourceAsync();

            await Task.WhenAll(latestVerTask, channelsTask, modelSrcTask);

            _plan = HardwareDetector.BuildInstallPlan(
                hw,
                await channelsTask,
                await latestVerTask,
                await modelSrcTask);

            HardwareTitleText.Text = _plan.SummaryTitle;
            HardwareDetailText.Text = _plan.SummaryDetail;
            InstallButton.IsEnabled = _plan.CanInstall;

            if (!_plan.CanInstall)
            {
                ProgressStatusText.Text = _plan.BlockReason;
            }
        }
        catch (Exception ex)
        {
            HardwareTitleText.Text = "Hardware Scan Error";
            HardwareDetailText.Text = ex.Message;
        }
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_plan is null || !_plan.CanInstall) return;

        InstallButton.IsEnabled = false;
        PreloadWeightsCheckBox.IsEnabled = false;
        RegisterMenuCheckBox.IsEnabled = false;
        InstallProgressBar.Visibility = Visibility.Visible;

        _cts = new CancellationTokenSource();
        var progress = new Progress<(int Percent, string Message)>(update =>
        {
            InstallProgressBar.Value = update.Percent;
            ProgressStatusText.Text = update.Message;
        });

        try
        {
            var provisioner = new UvProvisioner();
            await provisioner.InstallOrUpdateAsync(
                _plan,
                PreloadWeightsCheckBox.IsChecked == true,
                progress,
                _cts.Token);

            if (RegisterMenuCheckBox.IsChecked == true && Environment.ProcessPath is { } exePath)
            {
                HkcuContextMenuManager.Register(exePath);
            }

            InstallSucceeded = true;
            MessageBox.Show(
                this,
                "PaddleOCR-VL has been installed and configured.\n\nRight-click any PDF or folder in Windows Explorer and choose 'Show more options' -> 'Convert to Markdown'.",
                "Setup Complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            ProgressStatusText.Text = "Installation cancelled.";
            InstallButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ProgressStatusText.Text = $"Installation failed: {ex.Message}";
            InstallButton.IsEnabled = true;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        if (!InstallButton.IsEnabled) return;
        DialogResult = false;
        Close();
    }
}
