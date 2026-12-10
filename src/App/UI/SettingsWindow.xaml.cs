using System.Windows;
using System.Windows.Controls;
using PaddleOCR.MD.Hardware;
using PaddleOCR.MD.Models;
using PaddleOCR.MD.Provisioning;
using PaddleOCR.MD.Registry;

namespace PaddleOCR.MD.UI;

public partial class SettingsWindow : Window
{
    private AppSettings _settings;

    public SettingsWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        LoadValues();
    }

    private void LoadValues()
    {
        VersionSummaryText.Text = _settings.IsEngineInstalled
            ? $"Installed: PaddleOCR {_settings.InstalledPaddleOcrVersion} | PaddlePaddle {_settings.InstalledPaddleVersion} ({_settings.InstalledWheelChannel})"
            : "PaddleOCR-VL engine is not installed yet.";

        SelectByTag(DeviceComboBox, _settings.DevicePreference.ToString());
        SelectByTag(CollisionComboBox, _settings.CollisionPolicy.ToString());

        ContextMenuCheckBox.IsChecked = HkcuContextMenuManager.IsRegistered();
        ClassicMenuCheckBox.IsChecked = HkcuContextMenuManager.IsClassicContextMenuEnabled();
    }

    private static void SelectByTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        box.SelectedIndex = 0;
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

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceComboBox.SelectedItem is ComboBoxItem devItem &&
            Enum.TryParse<DevicePreference>(devItem.Tag?.ToString(), out var devPref))
        {
            _settings.DevicePreference = devPref;
        }

        if (CollisionComboBox.SelectedItem is ComboBoxItem colItem &&
            Enum.TryParse<CollisionPolicy>(colItem.Tag?.ToString(), out var colPolicy))
        {
            _settings.CollisionPolicy = colPolicy;
        }

        _settings.Save();

        if (ContextMenuCheckBox.IsChecked == true)
        {
            if (Environment.ProcessPath is { } exePath)
                HkcuContextMenuManager.Register(exePath);
        }
        else
        {
            HkcuContextMenuManager.Unregister();
        }

        HkcuContextMenuManager.SetClassicContextMenuEnabled(ClassicMenuCheckBox.IsChecked == true);
        Close();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
