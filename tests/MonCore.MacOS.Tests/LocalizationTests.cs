using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class LocalizationTests
{
    internal static IEnumerable<string> SupportedLanguages => UiText.Languages.Where(choice => choice.Id != "System").Select(choice => choice.Id);
    [TestCase("System", "de-AT", "de")]
    [TestCase("System", "de-CH", "de")]
    [TestCase("System", "es-MX", "es")]
    [TestCase("System", "fr-FR", "fr")]
    [TestCase("System", "fr-CA", "fr")]
    [TestCase("System", "ja-JP", "ja")]
    [TestCase("System", "ko-KR", "ko")]
    [TestCase("System", "pl-PL", "pl")]
    [TestCase("System", "pt-BR", "pt-BR")]
    [TestCase("System", "ru-RU", "ru")]
    [TestCase("System", "zh-CN", "zh-Hans")]
    [TestCase("System", "zh-SG", "zh-Hans")]
    [TestCase("System", "zh-TW", "en")]
    [TestCase("zh-Hans", "zh-TW", "zh-Hans")]
    [TestCase("System", "pt-PT", "en")]
    [TestCase("System", "nl-NL", "en")]
    [TestCase("DE", "en-US", "de")]
    [TestCase("en", "de-DE", "en")]
    public void SystemLanguageUsesSupportedParentAndExplicitLanguageWins(string requested, string system, string expected) =>
        Assert.That(UiText.ResolveLanguage(requested, CultureInfo.GetCultureInfo(system)), Is.EqualTo(expected));

    [AvaloniaTest, TestCase("de", "de-DE"), TestCase("fr", "fr-FR"), TestCase("ja", "ja-JP"), TestCase("ko", "ko-KR"), TestCase("pl", "pl-PL"), TestCase("pt-BR", "pt-BR"), TestCase("ru", "ru-RU"), TestCase("zh-Hans", "zh-CN")]
    public void LocalizedDetailsPreserveIdentitiesNumericCultureAndCsvWhileExistingLabelsRefresh(string language, string culture)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var folder = Path.Combine(Path.GetTempPath(), "macmon-localized-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        (string Settings, string Footprint, string Files, string Nice, string Pid, string Group) expected = language switch
        {
            "de" => ("Einstellungen", "Physischer Speicherbedarf: 1,5", "Offene Dateien: 17", "Unix-Nice-Wert: -5", "Repräsentative PID", "keine Gruppensummen"),
            "fr" => ("Paramètres", "Empreinte physique : 1,5", "Fichiers ouverts : 17", "Valeur Unix nice : -5", "PID représentatif", "pas les totaux du groupe"),
            "ja" => ("設定", "物理フットプリント: 1.5", "開いているファイル数: 17", "Unix nice値: -5", "代表PID", "グループ全体の合計ではありません"),
            "ko" => ("설정", "물리 메모리 풋프린트: 1.5", "열린 파일 수: 17", "Unix nice 값: -5", "대표 PID", "그룹 합계가 아님"),
            "pl" => ("Ustawienia", "Fizyczny ślad pamięci: 1,5", "Otwarte pliki: 17", "Wartość Unix nice: -5", "Reprezentatywny PID", "nie sumy grupy"),
            "pt-BR" => ("Configurações", "Ocupação física: 1,5", "Arquivos abertos: 17", "Valor Unix nice: -5", "PID representativo", "não são totais do grupo"),
            "ru" => ("Настройки", "Физический объём памяти: 1,5", "Открытые файлы: 17", "Значение Unix nice: -5", "Представительный PID", "не итоги группы"),
            "zh-Hans" => ("设置", "物理内存占用：1.5", "打开的文件数：17", "Unix nice 值：-5", "代表性 PID", "不是组总计"),
            _ => throw new InvalidOperationException(language)
        };
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            UiText.Apply("en"); var label = UiText.Label("Settings");
            var sample = TablePresentationTests.Sample(); var process = sample.Processes[0];
            var english = Path.Combine(folder, "en.csv"); var localized = Path.Combine(folder, language + ".csv");
            CsvExport.Write(english, CsvExportKind.ProcessSamples, [sample], [], sample.Timestamp, 0, 0);
            UiText.Apply(language); Dispatcher.UIThread.RunJobs();
            Assert.That(label.Text, Is.EqualTo(expected.Settings));
            Assert.That(CultureInfo.CurrentUICulture.Name, Is.EqualTo(language));
            Assert.That(CultureInfo.CurrentCulture.Name, Is.EqualTo(culture));
            Assert.That(UiText.Format("Physical footprint: {0}", 1.5), Is.EqualTo(expected.Footprint));
            var text = ProcessDetails.Text(new(process, PinnedProcessState.Present), sample, true, true,
                applicationChecked: true, resources: new(process.Identity, sample.Timestamp, 123456, 17, -5));
            Assert.That(text, Does.Contain(expected.Files).And.Contain(expected.Nice));
            Assert.That(text, Does.Contain(expected.Pid).And.Contain(expected.Group));
            Assert.That(text, Does.Contain(process.ImagePath).And.Contain("UnixMicroseconds"));
            Assert.That(text, Does.Not.Contain("Current native process"));
            var preference = new MacPreferences { Language = language.ToUpperInvariant() }.Normalized(null);
            Assert.That(SettingsValues.From(preference).ApplyTo(preference, null).Language, Is.EqualTo(language));
            CsvExport.Write(localized, CsvExportKind.ProcessSamples, [sample], [], sample.Timestamp, 0, 0);
            Assert.That(File.ReadAllBytes(localized), Is.EqualTo(File.ReadAllBytes(english)));
            UiText.Apply("es"); Dispatcher.UIThread.RunJobs(); Assert.That(label.Text, Is.EqualTo("Configuración"));
            UiText.Apply("en"); Dispatcher.UIThread.RunJobs(); Assert.That(label.Text, Is.EqualTo("Settings"));
        }
        finally { UiText.Apply("en"); CultureInfo.CurrentCulture = originalCulture; Directory.Delete(folder, true); }
    }
    [Test]
    public void EmbeddedCatalogsHaveMatchingKeysAndPreserveEveryFormatSpecifier()
    {
        Dictionary<string, string> Catalog(string language)
        {
            using var stream = typeof(UiText).Assembly.GetManifestResourceStream($"MacMon.Localization.{language}.json")!;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
        }
        var english = Catalog("en");
        var embedded = typeof(UiText).Assembly.GetManifestResourceNames().Where(name => name.StartsWith("MacMon.Localization.") && name.EndsWith(".json"))
            .Select(name => name["MacMon.Localization.".Length..^5]);
        Assert.That(embedded, Is.EquivalentTo(SupportedLanguages), "Every embedded catalog must be enabled and every enabled language must be embedded.");
        Assert.That(english.Count, Is.GreaterThan(590));
        foreach (var language in UiText.Languages.Where(choice => choice.Id is not ("en" or "System")))
        {
            var translated = Catalog(language.Id);
            Assert.That(translated.Keys, Is.EquivalentTo(english.Keys), language.Id);
            foreach (var pair in translated)
            {
                Assert.That(pair.Value, Is.Not.Empty);
                Assert.That(System.Text.CompositeFormat.Parse(pair.Value).MinimumArgumentCount,
                    Is.EqualTo(System.Text.CompositeFormat.Parse(pair.Key).MinimumArgumentCount), language.Id + ": " + pair.Key);
            }
        }
    }
    [Test]
    public void SpanishDetailsUsageJobsAndCaptureReportsLocalizeWithoutChangingIdentitiesOrCsv()
    {
        var sample = TablePresentationTests.Sample(); var process = sample.Processes[0];
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "example.job"), process.ProcessId, 0, process.Identity);
        var snapshot = new LaunchdSnapshot(sample.Timestamp, context, [job]);
        var folder = Path.Combine(Path.GetTempPath(), "macmon-localization-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        try
        {
            UiText.Apply("en");
            var english = Path.Combine(folder, "en.csv"); var spanish = Path.Combine(folder, "es.csv");
            CsvExport.Write(english, CsvExportKind.ProcessSamples, [sample], [], sample.Timestamp, 0, 0);
            UiText.Apply("es");
            var text = ProcessDetails.Text(new(process, PinnedProcessState.Present), sample, false, true);
            Assert.That(text, Does.Contain("Observado:").And.Contain("Vista:").And.Contain("Hilos:"));
            Assert.That(text, Does.Not.Contain("View:").And.Not.Contain("Threads:"));
            Assert.That(text, Does.Contain(process.ImagePath).And.Contain("UnixMicroseconds"));
            Assert.That(new ProcessRow(process, State: PinnedProcessState.NotRecorded).Name, Does.Contain("No registrado"));
            var details = LaunchdPresentation.Details(job, sample.Timestamp, sample, true, false);
            Assert.That(details, Does.Contain("Última terminación:").And.Contain("example.job").And.Contain("UID 501"));
            Assert.That(LaunchdPresentation.Rows(snapshot, sample, true, "", 0, 0).Single().State, Is.EqualTo(UiText.Get("Running")));
            Assert.That(LaunchdWorkers.Build(job, snapshot, sample, true).Text(), Does.Contain("Árbol de procesos observado"));
            var ledger = new UsageLedger(sample.Timestamp, MacFrameSource.IdentityPolicy); ledger.Add(sample);
            var usage = UsagePresentation.Report(UsagePresentation.Rows(ledger, "", UsageSort.Cpu), ledger.Since);
            Assert.That(usage, Does.Contain("Uso de la sesión").And.Contain("Tiempo de CPU").And.Contain(process.ImagePath));
            var fired = new CaptureFired(new(CaptureMetric.Cpu, true, 90, 1), sample, sample, 95, [95]);
            var report = MacCaptureReports.AutomaticText(fired);
            Assert.That(report, Does.StartWith(MacCaptureReports.OwnershipMarker + "\n"));
            Assert.That(report, Does.Contain("Regla:").And.Contain("Valor máximo:").And.Contain("Frecuencia estimada de CPU:"));
            var record = MacCaptureReports.Create(fired, folder); MacCaptureReports.Write(record, report);
            Assert.That(MacCaptureReports.LoadRecords(folder).Single().Id, Is.EqualTo(record.Id));
            Assert.That(File.ReadAllText(record.ReportPath), Does.Contain("MacMon metadata: "));
            CsvExport.Write(spanish, CsvExportKind.ProcessSamples, [sample], [], sample.Timestamp, 0, 0);
            Assert.That(File.ReadAllBytes(spanish), Is.EqualTo(File.ReadAllBytes(english)), "CSV headers, timestamps and numeric values remain invariant");
        }
        finally { UiText.Apply("en"); Directory.Delete(folder, true); }
    }
    [AvaloniaTest]
    public void ExistingRankingPlaceholdersAndGaugeAccessibilityFollowLanguageChanges()
    {
        var box = new ComboBox(); var menu = new RankingMenu(box, [(0, "CPU")], 0, headerChoices: [(1, "Name")]);
        menu.Sort = 1;
        var gauge = new ResourceGauge { Title = "Memory" }; var root = new StackPanel { Children = { box, gauge } };
        var window = new Window { Content = root };
        var chart = new CpuChart();
        try
        {
            window.Show();
            UiText.Apply("es"); Dispatcher.UIThread.RunJobs();
            Assert.That(box.PlaceholderText, Is.EqualTo("Nombre"));
            Assert.That(Avalonia.Automation.AutomationProperties.GetHelpText(chart), Does.StartWith("Izquierda y Derecha"));
            gauge.Update(new(30, 70, 100, "30.0%", "0–100%"), "");
            Assert.That(Avalonia.Automation.AutomationProperties.GetName(gauge), Does.Contain("Memoria").And.Contain("Escala"));
            var panel = new ResourceDetailsView();
            panel.Update(ResourceDetails.Create(ResourceMetric.Memory, sample: null, memory: null, GaugeReading.Empty, 10));
            Assert.That(panel.FindControl<TextBlock>("DetailStatus")!.Text, Is.EqualTo(UiText.Get("Waiting for live readings…")));
            UiText.Apply("en"); Dispatcher.UIThread.RunJobs();
            Assert.That(box.PlaceholderText, Is.EqualTo("Name"));
            Assert.That(Avalonia.Automation.AutomationProperties.GetHelpText(chart), Does.StartWith("Left and Right"));
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
    [AvaloniaTest, TestCase("es"), TestCase("de"), TestCase("fr"), TestCase("ja"), TestCase("ko"), TestCase("pl"), TestCase("pt-BR"), TestCase("ru"), TestCase("zh-Hans")]
    public void LocalizedDetailAndConfirmationActionsFitAtMinimumSize(string language)
    {
        UiText.Apply(language); var sample = TablePresentationTests.Sample();
        try
        {
            foreach (var confirmation in new[] { false, true })
            {
                var dialog = new ProcessDialog("Process properties", ProcessDetails.Text(new(sample.Processes[0], PinnedProcessState.Present), sample, false, false), confirmation)
                    { Width = 480, Height = 320, Position = new PixelPoint(0, 0) };
                try
                {
                    dialog.Show(); Dispatcher.UIThread.RunJobs();
                    foreach (var name in new[] { "CopyDetails", "CancelAction", "ConfirmAction" })
                    {
                        var button = dialog.FindControl<Button>(name)!; if (!button.IsVisible) continue;
                        var point = button.TranslatePoint(default, dialog)!.Value;
                        Assert.That(point.X, Is.GreaterThanOrEqualTo(0));
                        Assert.That(point.X + button.Bounds.Width, Is.LessThanOrEqualTo(dialog.ClientSize.Width));
                        Assert.That(point.Y + button.Bounds.Height, Is.LessThanOrEqualTo(dialog.ClientSize.Height));
                    }
                    using var frame = dialog.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                    if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } output)
                    { Directory.CreateDirectory(output); frame!.Save(Path.Combine(output, $"details-{language}-{confirmation}.png"), PngBitmapEncoderOptions.Default); }
                }
                finally { dialog.Close(); }
            }
        }
        finally { UiText.Apply("en"); }
    }
}
