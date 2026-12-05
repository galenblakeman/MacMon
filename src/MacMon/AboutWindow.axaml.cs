using Avalonia.Controls;
using System.Runtime.InteropServices;

namespace MacMon;

public sealed partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        ProductVersion.Text = $"MacMon {typeof(AboutWindow).Assembly.GetName().Version?.ToString(3)}";
        AboutRuntime.Text = $"{RuntimeInformation.FrameworkDescription} · {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}";
        OpenLogsFolder.Click += async (_, _) =>
        {
            if (LocalDiagnostics.Current is not { Available: true, DirectoryPath: { } folder })
            { await new ProcessDialog("Diagnostic logs", UiText.Get("Diagnostic logging is unavailable for this session.")).ShowDialog<bool>(this); return; }
            try
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/open")
                    { ArgumentList = { folder }, UseShellExecute = false });
                if (process is null) throw new InvalidOperationException();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode != 0) throw new InvalidOperationException();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
            { await new ProcessDialog("Diagnostic logs", UiText.Get("Could not open the diagnostic logs folder.")).ShowDialog<bool>(this); }
        };
        CancelAction.Click += (_, _) => Close();
    }
}
