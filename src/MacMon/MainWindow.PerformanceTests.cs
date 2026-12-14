namespace MacMon;

public sealed partial class MainWindow
{
    private PerformanceTests.PerformanceTestsWindow? _performanceTestsWindow;
    internal bool HasRunningPerformanceTest => _performanceTestsWindow?.IsRunning == true;
    internal async Task StopPerformanceTestsForShutdown()
    {
        if (_performanceTestsWindow is not { } window) return;
        await window.StopForShutdown();
        window.Close();
    }
    private Task ShowPerformanceTests()
    {
        if (_performanceTestsWindow is null)
        {
            var window = new PerformanceTests.PerformanceTestsWindow(() => _source.Sensors,
                () => _preferences.HardwareSensorsEnabled, () => _preferences.Fahrenheit, settings: _preferences.PerformanceTests);
            window.SettingsChanged += settings => _preferences = _preferences with { PerformanceTests = settings };
            _performanceTestsWindow = window;
            window.Closed += (_, _) => { if (ReferenceEquals(_performanceTestsWindow, window)) _performanceTestsWindow = null; };
            window.Show(this);
        }
        else
        {
            _performanceTestsWindow.WindowState = Avalonia.Controls.WindowState.Normal;
            _performanceTestsWindow.Activate();
        }
        return Task.CompletedTask;
    }
}
