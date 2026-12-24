namespace Thambi.Core.Pointing;

/// <summary>
/// Port of ScreenBusynessMap.swift: a coarse "how busy is each part of the screen" grid, built from
/// the screenshot already taken for the question. Busy = lots of edges (text, icons, borders).
/// The arrow placement uses it to put the arrow, the mascot and the label where they cover the
/// least content. All queries are in the monitor's logical units (DIPs), top-left origin.
/// </summary>
public sealed class ScreenBusynessMap
{
    public SizeD ScreenSize { get; }
    /// <summary>How light each part is, from the same decoded picture. Null for a map made without one.</summary>
    public ScreenBrightness? Brightness { get; }
    private readonly int _columns;
    private readonly int _rows;
    private readonly float[] _density;
    private readonly float[] _dilated;
    private readonly float[] _summedArea;

    /// <summary>Builds the map from an 8-bit grayscale image. Cells are 4x4 pixels of that image.</summary>
    public static ScreenBusynessMap FromGrayscale(ReadOnlySpan<byte> pixels, int width, int height, SizeD screenSize)
    {
        const int cellSize = 4;
        const int edgeThreshold = 32; // |dx| + |dy| of 0...255 luminance
        var columns = Math.Max(1, width / cellSize);
        var rows = Math.Max(1, height / cellSize);
        var edgeCounts = new float[columns * rows];
        if (width > 2 && height > 2)
        {
            for (var y = 1; y < height - 1; y++)
            {
                var rowOffset = y * width;
                var cellRow = Math.Min(rows - 1, y / cellSize);
                for (var x = 1; x < width - 1; x++)
                {
                    var horizontal = Math.Abs(pixels[rowOffset + x + 1] - pixels[rowOffset + x - 1]);
                    var vertical = Math.Abs(pixels[rowOffset + x + width] - pixels[rowOffset + x - width]);
                    if (horizontal + vertical > edgeThreshold)
                        edgeCounts[cellRow * columns + Math.Min(columns - 1, x / cellSize)] += 1;
                }
            }
        }
        const float pixelsPerCell = cellSize * cellSize;
        // x2: text rarely fills more than half a cell.
        var density = edgeCounts.Select(count => Math.Min(1f, count / pixelsPerCell * 2)).ToArray();
        return new ScreenBusynessMap(density, columns, rows, screenSize, ScreenBrightness.FromGrayscale(pixels, width, height, screenSize, cellSize));
    }

    /// <summary>Direct construction from a density grid (also used by tests).</summary>
    public ScreenBusynessMap(float[] density, int columnCount, int rowCount, SizeD screenSize, ScreenBrightness? brightness = null)
    {
        if (density.Length != columnCount * rowCount) throw new ArgumentException("density must have columns x rows cells");
        ScreenSize = screenSize;
        Brightness = brightness;
        _columns = columnCount;
        _rows = rowCount;
        _density = density;

        // Each cell replaced by the max of its 3x3 neighbourhood: roughly a ~9pt-thick arrow line.
        _dilated = new float[density.Length];
        for (var row = 0; row < rowCount; row++)
        for (var column = 0; column < columnCount; column++)
        {
            var maximum = 0f;
            for (var r = Math.Max(0, row - 1); r <= Math.Min(rowCount - 1, row + 1); r++)
            for (var c = Math.Max(0, column - 1); c <= Math.Min(columnCount - 1, column + 1); c++)
                maximum = Math.Max(maximum, density[r * columnCount + c]);
            _dilated[row * columnCount + column] = maximum;
        }

        _summedArea = new float[(columnCount + 1) * (rowCount + 1)];
        for (var row = 0; row < rowCount; row++)
        {
            var runningRowSum = 0f;
            for (var column = 0; column < columnCount; column++)
            {
                runningRowSum += density[row * columnCount + column];
                _summedArea[(row + 1) * (columnCount + 1) + column + 1] = _summedArea[row * (columnCount + 1) + column + 1] + runningRowSum;
            }
        }
    }

    private double PointsPerColumn => ScreenSize.Width / _columns;
    private double PointsPerRow => ScreenSize.Height / _rows;

    /// <summary>Average busyness (0..1) inside a rectangle. Parts off the screen count as busy.</summary>
    public float MeanBusyness(RectD rect)
    {
        var clipped = rect.Intersect(new RectD(0, 0, ScreenSize.Width, ScreenSize.Height));
        if (clipped.IsEmpty || rect.Width <= 0 || rect.Height <= 0) return 1;

        var firstColumn = Math.Clamp((int)(clipped.Left / PointsPerColumn), 0, _columns - 1);
        var lastColumn = Math.Max(firstColumn, Math.Min(_columns - 1, (int)((clipped.Right - 0.001) / PointsPerColumn)));
        var firstRow = Math.Clamp((int)(clipped.Top / PointsPerRow), 0, _rows - 1);
        var lastRow = Math.Max(firstRow, Math.Min(_rows - 1, (int)((clipped.Bottom - 0.001) / PointsPerRow)));

        var stride = _columns + 1;
        var sum = _summedArea[(lastRow + 1) * stride + lastColumn + 1]
            - _summedArea[firstRow * stride + lastColumn + 1]
            - _summedArea[(lastRow + 1) * stride + firstColumn]
            + _summedArea[firstRow * stride + firstColumn];
        var cellCount = (float)((lastColumn - firstColumn + 1) * (lastRow - firstRow + 1));
        var insideMean = sum / cellCount;
        var insideFraction = (float)(clipped.Width * clipped.Height / (rect.Width * rect.Height));
        return insideMean * insideFraction + (1 - insideFraction);
    }

    /// <summary>Average busyness (0..1) along a line of arrow thickness.</summary>
    public float BusynessAlongSegment(PointD start, PointD end)
    {
        var length = start.DistanceTo(end);
        var sampleCount = Math.Max(2, (int)(length / Math.Max(1, Math.Min(PointsPerColumn, PointsPerRow))));
        var total = 0f;
        for (var i = 0; i <= sampleCount; i++)
        {
            var fraction = (double)i / sampleCount;
            total += DilatedAt(new PointD(start.X + (end.X - start.X) * fraction, start.Y + (end.Y - start.Y) * fraction));
        }
        return total / (sampleCount + 1);
    }

    private float DilatedAt(PointD point)
    {
        if (point.X < 0 || point.Y < 0 || point.X >= ScreenSize.Width || point.Y >= ScreenSize.Height) return 1;
        var column = Math.Min(_columns - 1, (int)(point.X / PointsPerColumn));
        var row = Math.Min(_rows - 1, (int)(point.Y / PointsPerRow));
        return _dilated[row * _columns + column];
    }
}
