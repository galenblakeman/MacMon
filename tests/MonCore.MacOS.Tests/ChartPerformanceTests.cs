using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ChartPerformanceTests
{
    private sealed class PolylineCanvas(Point[][] series, bool expandedStroke = false, int sliceWidth = 0) : Control
    {
        public override void Render(DrawingContext context)
        {
            foreach (var points in series)
            {
                var pen = new Pen(Brushes.Blue, 1.7);
                if (sliceWidth > 0 && points.Length > 1)
                {
                    ChartPolyline.DrawStroke(context, new IReadOnlyList<Point>[] { points }, pen,
                        new Rect(Bounds.Size), sliceWidth: sliceWidth);
                    continue;
                }
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(points[0], false);
                    foreach (var point in points.Skip(1)) path.LineTo(point);
                    path.EndFigure(false);
                }
                if (expandedStroke) context.DrawGeometry(Brushes.Blue, null, geometry.GetWidenedGeometry(pen));
                else context.DrawGeometry(null, pen, geometry);
            }
        }
    }

    [AvaloniaTest]
    public void MeasureRetainedPolylineRasterization()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_POLYLINE_BENCHMARK_OUTPUT");
        if (output is null) Assert.Ignore("Set MACMON_POLYLINE_BENCHMARK_OUTPUT");
        var random = new Random(7812);
        var input = Environment.GetEnvironmentVariable("MACMON_CHART_POLYLINES_INPUT");
        var original = input is not null ? JsonSerializer.Deserialize<double[][][]>(File.ReadAllText(input))!
            .Select(series => series.Select(point => new Point(point[0], point[1])).ToArray()).ToArray()
            : Enumerable.Range(0, 6).Select(metric => Enumerable.Range(0, 1800)
            .Select(i => new Point(i * .5, 20 + metric * 40 + (metric switch
            {
                0 => 12 * Math.Sin(i / 15d) + random.NextDouble(),
                1 => .01 * Math.Sin(i / 35d),
                2 => i % 130 < 10 ? random.NextDouble() * 35 : 0,
                3 => i % 30 < 2 ? 25 : 0,
                _ => 0
            }))).ToArray()).ToArray();
        var results = new List<object>();
        var width = Math.Max(900, Math.Ceiling(original.SelectMany(series => series).Max(point => point.X) + 20));
        var height = Math.Max(300, Math.Ceiling(original.SelectMany(series => series).Max(point => point.Y) + 20));
        foreach (var tolerance in new[] { 0d, .05, .25 })
        foreach (var (expandedStroke, sliceWidth) in new[] { (false, 0), (true, 0), (false, 64), (false, 128), (false, 256) })
        {
            var series = tolerance == 0 ? original : original.Select(points =>
            { var copy = points.ToList(); ChartPolyline.Simplify(copy, tolerance); return copy.ToArray(); }).ToArray();
            var canvas = new PolylineCanvas(series, expandedStroke, sliceWidth);
            canvas.Measure(new Size(width, height)); canvas.Arrange(new Rect(0, 0, width, height));
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)width * 2, (int)height * 2), new Vector(192, 192));
            void Draw() => bitmap.Render(canvas);
            var warmup = Stopwatch.GetTimestamp();
            do { Draw(); } while (Stopwatch.GetElapsedTime(warmup).TotalSeconds < 1);
            var times = new List<double>();
            for (var batch = 0; batch < 7; batch++)
            {
                var start = Stopwatch.GetTimestamp();
                for (var iteration = 0; iteration < 20; iteration++) Draw();
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds / 20);
            }
            times.Sort();
            results.Add(new { tolerance, expandedStroke, sliceWidth, vertices = series.Sum(points => points.Length), milliseconds = times[3] });
            if (input is not null && tolerance == .25)
                bitmap.Save(output! + $".expanded-{expandedStroke}.slice-{sliceWidth}.png", PngBitmapEncoderOptions.Default);
        }
        File.WriteAllText(output!, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    }

    [AvaloniaTest]
    public void MeasureFullRetainedChartDrawing()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_CHART_BENCHMARK_OUTPUT");
        if (output is null) Assert.Ignore("Set MACMON_CHART_BENCHMARK_OUTPUT");
        var prototype = ResourceChartTests.Samples();
        var history = Enumerable.Range(0, 1800).Select(second => prototype[second % prototype.Length] with
        {
            Timestamp = DateTimeOffset.UnixEpoch.AddSeconds(second),
            MonotonicTimestamp = (second + 1L) * Stopwatch.Frequency,
            Resources = prototype[second % prototype.Length].Resources with { DiskActivePercent = second % 100, GpuPercent = 35 }
        }).ToArray();
        var results = new List<object>();
        foreach (var mode in new[] { ResourceChartMode.Overlay, ResourceChartMode.SmallMultiples, ResourceChartMode.Focus })
        {
            var chart = new CpuChart { Mode = mode, VisibleMetrics = 31, RangeSeconds = 1800, FocusMetric = 2 };
            chart.Update(history);
            var window = new Window { Width = 1000, Height = 350, Content = chart };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.That(chart.Bounds.Width, Is.GreaterThan(0));
            try
            {
                void Draw()
                {
                    var group = new DrawingGroup();
                    using var context = group.Open();
                    chart.Render(context);
                }
                var warmup = Stopwatch.GetTimestamp();
                do { Draw(); } while (Stopwatch.GetElapsedTime(warmup).TotalSeconds < 1);
                var times = new List<double>();
                var allocations = new List<long>();
                for (var batch = 0; batch < 7; batch++)
                {
                    var bytes = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    for (var iteration = 0; iteration < 20; iteration++) Draw();
                    times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds / 20);
                    allocations.Add((GC.GetAllocatedBytesForCurrentThread()-bytes) / 20);
                }
                times.Sort(); allocations.Sort();
                results.Add(new { mode = mode.ToString(), milliseconds = times[3], bytes = allocations[3] });
            }
            finally { window.Close(); }
        }
        File.WriteAllText(output!, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    }
}
