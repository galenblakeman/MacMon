namespace MacMon;

/// <summary>Preferences pages in WinMon order, limited to available Mac controls.</summary>
public static class SettingsSection
{
    public const int General = 0, Appearance = 1, Devices = 2, History = 3, Sensors = 4,
        ProcessTraffic = 5, AutomaticCaptures = 6, Updates = 7;
    public const int Count = 8;
}
