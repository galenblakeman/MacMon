using Avalonia;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ChartPolylineTests
{
    [Test]
    public void FlatAndStraightHistoriesKeepTheirEndpoints()
    {
        foreach (var slope in new[] { 0d, .01, -2 })
        {
            var points = Enumerable.Range(0, 1800).Select(x => new Point(x * .3, 15 + slope * x)).ToList();
            var endpoints = new[] { points[0], points[^1] };
            ChartPolyline.Simplify(points);
            Assert.That(points, Is.EqualTo(endpoints));
        }
    }

    [TestCase(.05)]
    [TestCase(.25)]
    public void EveryOmittedObservationStaysWithinTheDrawingErrorBound(double tolerance)
    {
        var random = new Random(7812);
        foreach (var noise in new[] { .01, .05, .1, 1, 100 })
        for (var trial = 0; trial < 10; trial++)
        {
            var original = Enumerable.Range(0, 1800).Select(x => new Point(x * .3,
                40 + Math.Sin(x / 90d) + noise * random.NextDouble())).ToArray();
            var reduced = original.ToList();
            ChartPolyline.Simplify(reduced, tolerance);
            Assert.That(reduced[0], Is.EqualTo(original[0]));
            Assert.That(reduced[^1], Is.EqualTo(original[^1]));
            var edge = 0;
            foreach (var point in original)
            {
                while (edge + 2 < reduced.Count && point.X > reduced[edge + 1].X) edge++;
                var a = reduced[edge]; var b = reduced[edge + 1];
                var y = a.Y + (b.Y - a.Y) * (point.X - a.X) / (b.X - a.X);
                Assert.That(Math.Abs(y - point.Y), Is.LessThanOrEqualTo(tolerance + .000000001));
            }
        }
    }

    [Test]
    public void IsolatedSpikesAndTimestampReversalsRemainVisible()
    {
        var points = new List<Point> { new(0, 0), new(1, 0), new(2, 100), new(3, 0), new(4, 0) };
        ChartPolyline.Simplify(points);
        Assert.That(points, Does.Contain(new Point(2, 100)));
        points = [new(0, 0), new(1, 1), new(1, 2), new(0, 3), new(2, 4)];
        var original = points.ToArray();
        ChartPolyline.Simplify(points);
        Assert.That(points, Is.EqualTo(original));
    }
}
