using System.Windows;
using PaddleOCR.MD.Hardware;
using PaddleOCR.MD.Models;
using PaddleOCR.MD.Provisioning;
using PaddleOCR.MD.Registry;

namespace PaddleOCR.MD.UI;

public partial class SettingsWindow : Window
{
    private AppSettings _settings;
    private bool _isInitializing = true;

    public SettingsWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        LoadValues();
        _isInitializing = false;
    }

    private void LoadValues()
    {
        VersionSummaryText.Text = _settings.IsEngineInstalled
            ? $"Installed: PaddleOCR {_settings.InstalledPaddleOcrVersion} | PaddlePaddle {_settings.InstalledPaddleVersion} ({_settings.InstalledWheelChannel})"
            : "PaddleOCR-VL engine is not installed yet.";

        ClassicMenuCheckBox.IsChecked = HkcuContextMenuManager.IsClassicContextMenuEnabled();
    }

    private void ClassicMenuCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        HkcuContextMenuManager.SetClassicContextMenuEnabled(ClassicMenuCheckBox.IsChecked == true);
    }

    private async void UpdateEngineButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateEngineButton.IsEnabled = false;
        UpdateStatusText.Text = "Checking hardware and latest PaddleOCR-VL version...";
        try
        {
            var hw = await Task.Run(HardwareDetector.Detect);
            var latestVer = await PaddleIndexResolver.GetLatestPaddleOcrVersionAsync();
            var channels = await PaddleIndexResolver.ProbeAvailableWheelChannelsAsync();
            var modelSrc = await PaddleIndexResolver.DetectBestModelSourceAsync();
            var plan = HardwareDetector.BuildInstallPlan(hw, channels, latestVer, modelSrc);

            if (!plan.CanInstall)
            {
                UpdateStatusText.Text = plan.BlockReason;
                return;
            }

            var progress = new Progress<(int Percent, string Message)>(p =>
            {
                UpdateStatusText.Text = $"{p.Percent}% — {p.Message}";
            });

            await new UvProvisioner().InstallOrUpdateAsync(plan, preloadModelWeights: false, progress);
            _settings = AppSettings.Load();
            LoadValues();
            UpdateStatusText.Text = "PaddleOCR-VL is up to date.";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Update failed: {ex.Message}";
        }
        finally
        {
            UpdateEngineButton.IsEnabled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
