using Avalonia;
using Avalonia.Media;

namespace MacMon;

internal static class ChartPolyline
{
    internal static void DrawStroke(DrawingContext context, IReadOnlyList<IReadOnlyList<Point>> segments,
        IPen pen, Rect plot, bool allowSlices = true, int sliceWidth = 128)
    {
        var sliced = allowSlices && plot.Width > sliceWidth * 2 && segments.Sum(segment => segment.Count) >= 512 &&
            pen.DashStyle is null && pen.LineCap == PenLineCap.Flat && pen.LineJoin == PenLineJoin.Miter;
        if (sliced)
            foreach (var segment in segments)
                for (var i = 1; i < segment.Count; i++)
                    if (segment[i].X <= segment[i - 1].X) sliced = false;
        if (!sliced)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
                foreach (var segment in segments)
                {
                    if (segment.Count < 2) continue;
                    path.BeginFigure(segment[0], false);
                    for (var i = 1; i < segment.Count; i++) path.LineTo(segment[i]);
                    path.EndFigure(false);
                }
            context.DrawGeometry(null, pen, geometry);
            return;
        }

        // Limit the rasterizer's active edge set. Keep neighboring vertices
        // beyond the full miter reach so clipping never removes a visible join.
        // Each slice contains every continuous segment, preserving gap edges
        // and the stroke's treatment of overlaps within the same series.
        var margin = pen.Thickness * pen.MiterLimit + 1;
        var starts = new int[segments.Count];
        for (var left = Math.Floor(plot.Left / sliceWidth) * sliceWidth; left < plot.Right; left += sliceWidth)
        {
            var geometry = new StreamGeometry();
            var populated = false;
            using (var path = geometry.Open())
                for (var index = 0; index < segments.Count; index++)
                {
                    var segment = segments[index];
                    if (segment.Count < 2) continue;
                    var start = starts[index];
                    while (start + 1 < segment.Count && segment[start + 1].X < left - margin) start++;
                    starts[index] = start;
                    var end = start;
                    while (end + 1 < segment.Count && segment[end].X <= left + sliceWidth + margin) end++;
                    if (segment[end].X < left - margin || segment[start].X > left + sliceWidth + margin) continue;
                    path.BeginFigure(segment[start], false);
                    for (var i = start + 1; i <= end; i++) path.LineTo(segment[i]);
                    path.EndFigure(false);
                    populated = true;
                }
            if (!populated) continue;
            using (context.PushClip(new Rect(left, plot.Top - margin, sliceWidth, plot.Height + margin * 2)))
                context.DrawGeometry(null, pen, geometry);
        }
    }

    // Only the drawing path is reduced. History, tooltips and sample selection
    // continue to use every original observation. Each omitted vertex stays
    // within tolerance vertically of its replacement line, in logical pixels.
    internal static void Simplify(List<Point> points, double tolerance = .25)
    {
        if (points.Count < 3) return;
        var count = points.Count;
        var written = 1;
        var anchor = points[0];
        var previous = anchor;
        var lower = double.NegativeInfinity;
        var upper = double.PositiveInfinity;
        for (var index = 1; index < count; index++)
        {
            var point = points[index];
            var dx = point.X - anchor.X;
            var slope = dx > 0 ? (point.Y - anchor.Y) / dx : double.NaN;
            if (!(slope >= lower && slope <= upper))
            {
                if (previous != anchor) points[written++] = previous;
                anchor = previous;
                lower = double.NegativeInfinity;
                upper = double.PositiveInfinity;
                dx = point.X - anchor.X;
            }
            if (dx <= 0)
            {
                // Equal/reversed timestamps must retain their original edges.
                points[written++] = point;
                anchor = point;
                lower = double.NegativeInfinity;
                upper = double.PositiveInfinity;
            }
            else
            {
                lower = Math.Max(lower, (point.Y - anchor.Y - tolerance) / dx);
                upper = Math.Min(upper, (point.Y - anchor.Y + tolerance) / dx);
            }
            previous = point;
        }
        if (points[written - 1] != previous) points[written++] = previous;
        points.RemoveRange(written, count - written);
    }
}
