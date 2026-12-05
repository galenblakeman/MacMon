using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class GaugeParityTests
{
    [AvaloniaTest]
    public void HoveringTheGaugeBodyOpensDetailsForEveryStyle()
    {
        var gauge = new ResourceGauge { Title = "CPU", Width = 160, Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20) };
        var requests = 0;
        gauge.EnableDetails(() => { requests++; return new("CPU", "Live", "CPU details", [new("Usage", "40%")]); });
        ToolTip.SetShowDelay(gauge, 0);
        var window = new Window { Width = 400, Height = 250, Content = new Grid { Children = { gauge } } };
        try
        {
            window.Show();
            foreach (var style in ResourceGauge.GaugeStyles)
            {
                gauge.GaugeStyle = style; Dispatcher.UIThread.RunJobs();
                foreach (var bodyPoint in new[] { new Point(2, 40), new Point(80, 40), new Point(158, 70) })
                {
                    window.MouseMove(new Point(350, 200)); Dispatcher.UIThread.RunJobs();
                    gauge.HideDetails();
                    var before = requests;
                    window.MouseMove(gauge.TranslatePoint(bodyPoint, window)!.Value); Dispatcher.UIThread.RunJobs();
                    Assert.That(gauge.IsPointerOver, Is.True, style + "/" + bodyPoint);
                    Assert.That(ToolTip.GetIsOpen(gauge), Is.True, style + "/" + bodyPoint);
                    Assert.That(requests, Is.GreaterThan(before), "Hover must refresh the details");
                }
            }
            window.MouseMove(new Point(350, 200)); Dispatcher.UIThread.RunJobs();
            Assert.That(gauge.IsPointerOver, Is.False);
        }
        finally { gauge.HideDetails(); window.Close(); }
    }

    [AvaloniaTest]
    public void GaugeTooltipContentFitsItsActualPopupAtBothWindowEdges()
    {
        var gauge = new ResourceGauge { Title = "GPU", Width = 140 };
        gauge.EnableDetails(() => new("GPU", "Live · updated 12:00:00 · " + new string('x', 80), new string('x', 500),
            [new("Registry identity", new string('x', 150)), new("Used Memory", "2.0 GiB")]));
        var window = new Window { Width = 800, Height = 700, Content = new Grid { Children = { gauge } } };
        try
        {
            window.Show();
            foreach (var horizontal in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
            foreach (var vertical in new[] { VerticalAlignment.Top, VerticalAlignment.Bottom })
            {
                gauge.HideDetails(); gauge.HorizontalAlignment = horizontal; gauge.VerticalAlignment = vertical;
                Dispatcher.UIThread.RunJobs(); ToolTip.SetIsOpen(gauge, true); Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var view = (ResourceDetailsView)ToolTip.GetTip(gauge)!;
                var presenter = view.GetVisualAncestors().OfType<ContentPresenter>().First();
                Assert.That(view.Bounds.Left, Is.GreaterThanOrEqualTo(0));
                Assert.That(view.Bounds.Right, Is.LessThanOrEqualTo(presenter.Bounds.Width + 1));
                var tip = view.GetVisualAncestors().OfType<ToolTip>().Single();
                var origin = view.TranslatePoint(default, tip)!.Value;
                Assert.That(origin.X, Is.GreaterThanOrEqualTo(0));
                Assert.That(origin.X + view.Bounds.Width, Is.LessThanOrEqualTo(tip.Bounds.Width));
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
                Assert.That(scroll.Extent.Width, Is.LessThanOrEqualTo(scroll.Viewport.Width + 1), "Long values must wrap inside the popup");
                Assert.That(view.FindControl<TextBlock>("DetailStatus")!.Bounds.Width, Is.LessThanOrEqualTo(view.Bounds.Width));
                gauge.HideDetails();
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void ArcCornerPeaksUseNarrowFallbackAndHideWithMissingReadingsOrBarStyles()
    {
        var gauge = new ResourceGauge { Title = "Memory", Width = 200 };
        var tile = new Border { Padding = new Thickness(5), BorderThickness = new Thickness(0, 0, 1, 0), Child = gauge,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = new Window { Width = 500, Height = 180, Content = tile };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var compact in new[] { false, true })
            foreach (var style in ResourceGauge.GaugeStyles)
            foreach (var width in new[] { 120, 200 })
            {
                UiText.Apply(language); gauge.IsCompact = compact; gauge.GaugeStyle = style; gauge.Width = width;
                gauge.Update(new(40, 78.3, 100, "40.0%", "0–100%"), "8.0 / 16.0 GiB"); Dispatcher.UIThread.RunJobs();
                var corner = gauge.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GaugeCorner");
                var arc = style is "Bowl" or "Needle" or "SegmentedArc";
                Assert.That(corner.Text, Is.EqualTo(!arc ? "" : "78.3%"));
                if (arc)
                {
                    Assert.That(AutomationProperties.GetName(corner), Is.EqualTo(UiText.Format("Peak {0}", "78.3%")));
                    var name = gauge.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GaugeName");
                    Assert.That(name.TranslatePoint(new(name.Bounds.Width, 0), gauge)!.Value.X,
                        Is.LessThanOrEqualTo(corner.TranslatePoint(default, gauge)!.Value.X + 1), "Title and peak must not overlap");
                    var right = corner.TranslatePoint(new(corner.Bounds.Width, 0), tile)!.Value.X;
                    Assert.That(tile.Bounds.Width - right, Is.EqualTo(12).Within(1));
                }
            }
            gauge.Update(GaugeReading.Empty, "Unavailable"); Dispatcher.UIThread.RunJobs();
            Assert.That(gauge.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GaugeCorner").Text, Is.Empty);
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [TestCase(0, 125000, "125.0KB/s")]
    [TestCase(125001, 250000, "250.0KB/s")]
    [TestCase(250001, 625000, "625.0KB/s")]
    [TestCase(625001, 1250000, "1.2MB/s")]
    [TestCase(125000000, 125000000, "125.0MB/s")]
    public void NetworkScalesUseRoundedBitRates(double peak, double maximum, string label)
    {
        Assert.That(ResourceGaugeHistory.NetworkMaximum(peak), Is.EqualTo(maximum));
        Assert.That(ResourceGaugeHistory.NetworkScaleLabel(maximum), Is.EqualTo(label));
    }
}
