using System.Globalization;
using System.Text.RegularExpressions;

namespace Thambi.Core.Drawing;

/// <summary>Sampling a plot, the points the app works out itself, and axis ticks (ThambiDrawing.swift).</summary>
public static class PlotMath
{
    /// <summary>The curve as runs of points; a run ends where the formula has no value or jumps (an asymptote).</summary>
    public static IReadOnlyList<IReadOnlyList<PointD>> Samples(PlotCurve curve, int count = 240)
    {
        var runs = new List<IReadOnlyList<PointD>>();
        var current = new List<PointD>();
        void Finish()
        {
            if (current.Count > 1) runs.Add(current);
            current = [];
        }
        var step = (curve.MaxX - curve.MinX) / Math.Max(1, count - 1);
        for (var i = 0; i < count; i++)
        {
            var x = curve.MinX + i * step;
            if (curve.Formula.Value(x) is not { } y || Math.Abs(y) >= 1e6) { Finish(); continue; }
            // A leap from far above the axis to far below it is an asymptote, not a line.
            if (current.Count > 0)
            {
                var last = current[^1].Y;
                if (Math.Abs(y - last) > 1e3 || (y * last < 0 && Math.Abs(y) > 4 && Math.Abs(last) > 4)) Finish();
            }
            current.Add(new PointD(x, y));
        }
        Finish();
        return runs;
    }

    /// <summary>Where curves cross zero, cross each other, or turn: a change of sign, closed in by halving.</summary>
    public static IReadOnlyList<PlotPoint> MarkedPoints(PlotContent plot)
    {
        var found = new List<PlotPoint>();
        void Add(double x, double y)
        {
            if (found.Count >= 12 || found.Any(p => Math.Abs(p.X - x) < 1e-6 && Math.Abs(p.Y - y) < 1e-6)) return;
            found.Add(new PlotPoint(x, y, $"({Rounded(x)}, {Rounded(y)})"));
        }
        foreach (var mark in plot.Marks)
        {
            switch (mark)
            {
                case PlotMark.Roots:
                    foreach (var curve in plot.Curves)
                        foreach (var x in SignChanges(x => curve.Formula.Value(x), curve.MinX, curve.MaxX)) Add(x, 0);
                    break;
                case PlotMark.Crossings:
                    for (var i = 0; i < plot.Curves.Count; i++)
                        for (var j = i + 1; j < plot.Curves.Count; j++)
                        {
                            PlotCurve a = plot.Curves[i], b = plot.Curves[j];
                            foreach (var x in SignChanges(x => a.Formula.Value(x) - b.Formula.Value(x), Math.Max(a.MinX, b.MinX), Math.Min(a.MaxX, b.MaxX)))
                                if (a.Formula.Value(x) is { } y) Add(x, y);
                        }
                    break;
                case PlotMark.Peaks:
                    foreach (var curve in plot.Curves)
                    {
                        var width = (curve.MaxX - curve.MinX) * 1e-5;
                        foreach (var x in SignChanges(x => (curve.Formula.Value(x + width) - curve.Formula.Value(x - width)) / (2 * width), curve.MinX + width, curve.MaxX - width))
                            if (curve.Formula.Value(x) is { } y) Add(x, y);
                    }
                    break;
            }
        }
        return found;
    }

    private static List<double> SignChanges(Func<double, double?> function, double minX, double maxX)
    {
        var results = new List<double>();
        if (maxX <= minX) return results;
        const int count = 400;
        var step = (maxX - minX) / count;
        var previousX = minX;
        var previous = function(minX);
        for (var i = 1; i <= count; i++)
        {
            var x = minX + i * step;
            var value = function(x);
            if (value is { } now && previous is { } before)
            {
                if (before == 0) results.Add(previousX);
                else if (before * now < 0 && Math.Abs(before - now) < 1e3)
                {
                    double low = previousX, high = x, lowValue = before;
                    for (var n = 0; n < 50; n++)
                    {
                        var middle = (low + high) / 2;
                        if (function(middle) is not { } middleValue) break;
                        if (lowValue * middleValue <= 0) high = middle;
                        else (low, lowValue) = (middle, middleValue);
                    }
                    // At an asymptote the sign flips too, but the value there is huge, not zero.
                    var candidate = (low + high) / 2;
                    if (function(candidate) is { } at && Math.Abs(at) < 1e-3 * Math.Max(1, Math.Max(Math.Abs(before), Math.Abs(now)))) results.Add(candidate);
                }
            }
            (previousX, previous) = (x, value);
        }
        if (previous == 0) results.Add(previousX);
        return results;
    }

    /// <summary>A vertical range that shows the curves without letting one spike flatten everything else.</summary>
    public static (double Low, double High) VerticalRange(IEnumerable<IReadOnlyList<PointD>> runs, IEnumerable<PlotPoint> points)
    {
        var values = runs.SelectMany(r => r.Select(p => p.Y)).Order().ToArray();
        if (values.Length == 0) return (-1, 1);
        var trim = values.Length > 20 ? values.Length / 50 : 0;
        double low = values[trim], high = values[^(trim + 1)];
        foreach (var point in points)
        {
            low = Math.Min(low, point.Y);
            high = Math.Max(high, point.Y);
        }
        if (high - low < 1e-9) { low -= 1; high += 1; }
        var padding = (high - low) * 0.08;
        return (low - padding, high + padding);
    }

    /// <summary>Round tick values for an axis: 1, 2 or 5 times a power of ten apart.</summary>
    public static IReadOnlyList<double> Ticks(double low, double high, int target = 6)
    {
        if (high <= low || target <= 0) return [];
        var raw = (high - low) / target;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var normalized = raw / magnitude;
        var step = (normalized < 1.5 ? 1 : normalized < 3.5 ? 2 : normalized < 7.5 ? 5 : 10) * magnitude;
        var ticks = new List<double>();
        for (var value = Math.Ceiling(low / step) * step; value <= high + step * 1e-9 && ticks.Count < 40; value += step)
            ticks.Add(Math.Abs(value) < step * 1e-9 ? 0 : value);
        return ticks;
    }

    public static string TickLabel(double value)
    {
        if (value == 0) return "0";
        if (Math.Abs(value) >= 1000 || Math.Abs(value) < 0.01) return value.ToString("0.0e+00", CultureInfo.InvariantCulture);
        return Regex.Replace(value.ToString("0.00", CultureInfo.InvariantCulture), @"\.?0+$", "");
    }

    private static string Rounded(double value) => TickLabel(Math.Round(value * 100, MidpointRounding.AwayFromZero) / 100);
}
