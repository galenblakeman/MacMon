using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MacMon;
using NUnit.Framework;
using SkiaSharp;

namespace MonCore.MacOS.Tests;

public sealed class ChartStrokeRenderingTests
{
    private sealed class Canvas(IReadOnlyList<IReadOnlyList<Point>> segments, IPen pen, bool sliced, double offset) : Control
    {
        public override void Render(DrawingContext context)
        {
            context.DrawRectangle(Brushes.Black, null, new Rect(Bounds.Size));
            using var transform = context.PushTransform(Matrix.CreateTranslation(offset, offset));
            var plot = new Rect(0, 0, 1050, 160);
            using var clip = context.PushClip(plot);
            ChartPolyline.DrawStroke(context, segments, pen, plot, allowSlices: sliced);
        }
    }

    private static SKBitmap Render(IReadOnlyList<IReadOnlyList<Point>> segments, IPen pen, bool sliced, double offset, int scale)
    {
        var canvas = new Canvas(segments, pen, sliced, offset);
        canvas.Measure(new Size(1050, 160)); canvas.Arrange(new Rect(0, 0, 1050, 160));
        using var bitmap = new RenderTargetBitmap(new PixelSize(1050 * scale, 160 * scale), new Vector(96 * scale, 96 * scale));
        bitmap.Render(canvas);
        using var stream = new MemoryStream(); bitmap.Save(stream, PngBitmapEncoderOptions.Default); stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    private static IReadOnlyList<IReadOnlyList<Point>> Segments() => new IReadOnlyList<Point>[]
    {
        Enumerable.Range(0, 601).Select(i => new Point(i * .5, 40 + 20 * Math.Sin(i / 20d))).ToArray(),
        Enumerable.Range(0, 1361).Select(i => new Point(360 + i * .5,
            Math.Abs(360 + i * .5 - 512) < 1 ? 10 : 85 + 25 * Math.Sin(i / 15d))).ToArray(),
        Enumerable.Range(0, 2081).Select(i => new Point(i * .5, 145)).ToArray()
    };

    [AvaloniaTest]
    [TestCase(1, 0)]
    [TestCase(1, .25)]
    [TestCase(1, .5)]
    [TestCase(2, 0)]
    [TestCase(2, .25)]
    [TestCase(2, .5)]
    public void SlicedStrokesKeepPeaksGapEdgesAndContinuousCoverage(int scale, double offset)
    {
        var pen = new Pen(Brushes.Blue, 1.7);
        using var reference = Render(Segments(), pen, false, offset, scale);
        using var actual = Render(Segments(), pen, true, offset, scale);
        void Covers(SKBitmap source, SKBitmap target)
        {
            var ink = 0;
            for (var y = 1; y < source.Height - 1; y++)
            for (var x = 1; x < source.Width - 1; x++)
            {
                if (source.GetPixel(x, y).Blue < 160) continue;
                ink++;
                var nearby = false;
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++) nearby |= target.GetPixel(x + dx, y + dy).Blue >= 64;
                if (!nearby) Assert.Fail($"Missing stroke at {x},{y}");
            }
            Assert.That(ink, Is.GreaterThan(1000));
        }
        Covers(reference, actual); Covers(actual, reference);
        for (var x = 16 * scale; x < 1024 * scale; x++)
            Assert.That(actual.GetPixel(x, (int)Math.Floor((145 + offset) * scale)).Blue,
                Is.GreaterThan(180), $"Continuous horizontal stroke at x={x}");
        for (var x = 310 * scale; x < 350 * scale; x++)
        for (var y = 20 * scale; y < 120 * scale; y++)
            if (actual.GetPixel(x, y).Blue != 0) Assert.Fail("A gap was bridged");
    }

    [AvaloniaTest]
    [TestCase("dash")]
    [TestCase("round")]
    [TestCase("reverse")]
    public void PatternedRoundedAndNonmonotonicPathsUseTheUnchangedDrawing(string kind)
    {
        var segments = Segments();
        var pen = new Pen(Brushes.Blue, 1.7,
            kind == "dash" ? DashStyle.Dash : null, lineCap: kind == "round" ? PenLineCap.Round : PenLineCap.Flat);
        if (kind == "reverse") segments = new[] { segments[0].Reverse().ToArray() };
        using var reference = Render(segments, pen, false, 0, 1);
        using var actual = Render(segments, pen, true, 0, 1);
        Assert.That(actual.Pixels, Is.EqualTo(reference.Pixels));
    }
}
