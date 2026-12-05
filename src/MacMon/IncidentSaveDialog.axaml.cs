using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class IncidentSaveDialog : Window
{
    private readonly IncidentRecording _recording;
    private bool _busy;
    internal Func<string, Task<string?>>? PickFolder { get; set; }
    internal Func<string, Task<bool>>? ConfirmReplace { get; set; }
    internal int SecondsBeforeAndAfter => RangeChoice.SelectedIndex switch { 0 => 30, 1 => 60, 2 => 300, _ => 0 };
    internal string Folder => LocationPath.Text ?? "";
    public IncidentSaveDialog() : this(IncidentWorkspace.Capture([], [], null).Snapshot(), IncidentLibrary.Folder) { }
    internal IncidentSaveDialog(IncidentRecording recording, string folder)
    {
        InitializeComponent(); _recording = recording;
        SelectedMoment.Text = recording.Observations.Length > 0
            ? recording.Observations[recording.SelectedIndex].Sample.Timestamp.ToLocalTime().ToString("F")
            : UiText.Get("No retained observations");
        RangeChoice.ItemsSource = new[] { UiText.Get("±30 seconds"), UiText.Get("±1 minute"), UiText.Get("±5 minutes"), UiText.Get("Entire recording") };
        RangeChoice.SelectedIndex = 0;
        RangeChoice.SelectionChanged += (_, _) => UpdateCoverage();
        FileNameBox.Text = $"MacMon-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.mmincident";
        LocationPath.Text = folder;
        CancelAction.Click += (_, _) => Close();
        ChangeLocation.Click += async (_, _) => await ChooseLocation();
        SaveAction.Click += async (_, _) => { if (await ValidateChoice() is { } selection) Close(selection); };
        Opened += (_, _) => RangeChoice.Focus();
        UpdateCoverage();
    }
    private void UpdateCoverage()
    {
        var recording = IncidentSaveRange.Slice(_recording, SecondsBeforeAndAfter);
        RangeCoverage.Text = UiText.Format("{0} retained observations will be saved.", recording.Observations.Length);
    }
    internal async Task ChooseLocation()
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            var path = PickFolder is { } pick ? await pick(Folder) :
                (await StorageProvider.OpenFolderPickerAsync(new() { Title = UiText.Get("Location"), AllowMultiple = false,
                    SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Folder) })).FirstOrDefault()?.TryGetLocalPath();
            if (path is not null) { LocationPath.Text = path; ErrorText.IsVisible = false; }
        }
        catch (Exception ex) when (HistoryTrendNavigation.IsReadError(ex)) { ShowError(ex.Message); }
        finally { SetBusy(false); }
    }
    internal async Task<IncidentSaveSelection?> ValidateChoice()
    {
        if (_busy) return null;
        ErrorText.IsVisible = false;
        var name = FileNameBox.Text?.Trim() ?? "";
        if (name.Length == 0 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Any(character => char.IsControl(character) || character is '/' or '\\' or ':'))
        {
            ShowError(UiText.Get("Enter a valid file name.")); FileNameBox.Focus(); FileNameBox.SelectAll(); return null;
        }
        if (!Directory.Exists(Folder)) { ShowError(UiText.Get("Choose an existing folder.")); return null; }
        const string extension = ".mmincident";
        var path = Path.Combine(Folder, name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? name[..^extension.Length] + extension : name + extension);
        var overwrite = File.Exists(path);
        SetBusy(true);
        try
        {
            if (overwrite && !(ConfirmReplace is { } confirm ? await confirm(path) :
                await new ProcessDialog("Save incident", UiText.Format("Replace the existing incident file “{0}”?", Path.GetFileName(path)), true, "Replace").ShowDialog<bool>(this))) return null;
            return new(path, SecondsBeforeAndAfter, overwrite);
        }
        finally { SetBusy(false); }
    }
    private void ShowError(string text) { ErrorText.Text = text; ErrorText.IsVisible = true; }
    private void SetBusy(bool busy)
    { _busy = busy; SaveAction.IsEnabled = ChangeLocation.IsEnabled = FileNameBox.IsEnabled = RangeChoice.IsEnabled = !busy; }
}
