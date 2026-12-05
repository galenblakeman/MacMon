namespace MacMon;

public sealed partial class MainWindow
{
    private void InitializeGaugeDetails()
    {
        FullGaugeDetails.DetailsHeightRequested += SetGaugeDetailsHeight;
        CompactPanel.DetailsStrip.DetailsHeightRequested += SetGaugeDetailsHeight;
    }
    private void SetGaugeDetailsHeight(double height, bool settled)
    {
        FullGaugeDetails.DetailsHeight = CompactPanel.DetailsStrip.DetailsHeight = height;
        if (CompactMode)
        {
            var target = WindowViewState.CompactHeight + height;
            // Release the old constraint before either growing or shrinking the native window.
            MaxHeight = double.PositiveInfinity;
            MinHeight = target;
            Height = target;
            MaxHeight = target;
            if (settled) FitWindowToScreen();
        }
        else UpdateFullMinimumHeight();
        UpdateGaugeDetails();
    }
    private void UpdateFullMinimumHeight()
    {
        if (CompactMode) return;
        var notice = 0d;
        if (StatusLabel.IsVisible)
        {
            StatusLabel.Measure(new Avalonia.Size(Math.Max(100, ClientSize.Width - 32), double.PositiveInfinity));
            notice = StatusLabel.DesiredSize.Height + 6;
        }
        MinHeight = WindowViewState.FullMinimumHeight(_preferences.ChartPanelCollapsed,
            _preferences.ActivityPanelCollapsed, FullGaugeDetails.DetailsHeight) + notice;
    }
    private void UpdateGaugeDetails()
    {
        var strip = CompactMode ? CompactPanel.DetailsStrip : FullGaugeDetails;
        if (strip.DetailsHeight == 0) return;
        strip.SetSecondDiskVisible(SecondDiskCard.IsVisible);
        strip.Update(GaugeDetailReadings.Create(_session.HasLiveSample ? _session.Latest : null,
            _source.Memory, SecondDiskCard.IsVisible, _preferences.HardwareSensorsEnabled, _preferences.Fahrenheit, _source.Sensors, _source.Volume, _source.GpuPower, _preferences.CpuFanId,
            _source.GpuChoices.Any(g => g.Id == _session.Latest?.Resources.GpuId)
                ? _preferences.GpuFanChannels.GetValueOrDefault(_session.Latest?.Resources.GpuId ?? "") : null));
    }
}
