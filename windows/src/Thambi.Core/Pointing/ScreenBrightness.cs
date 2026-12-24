namespace Thambi.Core.Pointing;

/// <summary>
/// Port of ScreenBrightness.swift. How light each part of the screen is: the average grey of small
/// cells of the screenshot that was already taken for the question. <see cref="ScreenBusynessMap"/>
/// makes it from the same picture, so nothing is decoded twice. Marks use it to pick a deeper or a
/// brighter colour, and to notice later that the page under them is another one.
/// </summary>
public sealed class ScreenBrightness
{
    /// <summary>The size of a fingerprint, in cells.</summary>
    public const int FingerprintColumns = 16;
    public const int FingerprintRows = 8;

    public SizeD ScreenSize { get; }
    public int Columns { get; }
    public int Rows { get; }
    /// <summary>For every corner of the grid, the sum of all cells above and to the left of it.</summary>
    private readonly int[] _sums;

    private ScreenBrightness(int[] sums, int columns, int rows, SizeD screenSize)
    {
        _sums = sums;
        Columns = columns;
        Rows = rows;
        ScreenSize = screenSize;
    }

    /// <summary>From average greys, 0 (black) to 255 (white), row by row from the top left. Null when
    /// they do not add up to the grid.</summary>
    public static ScreenBrightness? FromCells(ReadOnlySpan<byte> cells, int columns, int rows, SizeD screenSize)
    {
        if (columns <= 0 || rows <= 0 || cells.Length != columns * rows || !(screenSize.Width > 0) || !(screenSize.Height > 0)) return null;
        var table = new int[(columns + 1) * (rows + 1)];
        for (var row = 0; row < rows; row++)
        {
            var rowSum = 0;
            for (var column = 0; column < columns; column++)
            {
                rowSum += cells[row * columns + column];
                table[(row + 1) * (columns + 1) + column + 1] = table[row * (columns + 1) + column + 1] + rowSum;
            }
        }
        return new ScreenBrightness(table, columns, rows, screenSize);
    }

    /// <summary>From an 8-bit grey picture, in cells of <paramref name="cellSize"/> pixels. Pixels left
    /// over at the right and bottom are not counted.</summary>
    public static ScreenBrightness? FromGrayscale(ReadOnlySpan<byte> pixels, int width, int height, SizeD screenSize, int cellSize = 4)
    {
        if (width <= 0 || height <= 0 || cellSize <= 0 || pixels.Length < width * height) return null;
        var columns = Math.Max(1, width / cellSize);
        var rows = Math.Max(1, height / cellSize);
        var cells = new byte[columns * rows];
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        {
            int sum = 0, count = 0;
            for (var y = row * cellSize; y < Math.Min(height, (row + 1) * cellSize); y++)
            for (var x = column * cellSize; x < Math.Min(width, (column + 1) * cellSize); x++)
            {
                sum += pixels[y * width + x];
                count++;
            }
            cells[row * columns + column] = (byte)((sum + count / 2) / Math.Max(1, count));
        }
        return FromCells(cells, columns, rows, screenSize);
    }

    /// <summary>The average brightness of an area of the screen, 0 (black) to 1 (white), or null when the
    /// area is not on the screen. Logical units, top-left origin.</summary>
    public double? Mean(RectD area)
    {
        double left = Math.Max(0, area.Left), right = Math.Min(ScreenSize.Width, area.Right);
        double top = Math.Max(0, area.Top), bottom = Math.Min(ScreenSize.Height, area.Bottom);
        if (!(left <= right) || !(top <= bottom)) return null;
        int firstColumn = Cell(left, Columns, ScreenSize.Width), firstRow = Cell(top, Rows, ScreenSize.Height);
        var lastColumn = Math.Max(firstColumn, Cell(right - 0.001, Columns, ScreenSize.Width));
        var lastRow = Math.Max(firstRow, Cell(bottom - 0.001, Rows, ScreenSize.Height));
        var stride = Columns + 1;
        var sum = _sums[(lastRow + 1) * stride + lastColumn + 1] - _sums[firstRow * stride + lastColumn + 1]
            - _sums[(lastRow + 1) * stride + firstColumn] + _sums[firstRow * stride + firstColumn];
        return (double)sum / ((lastColumn - firstColumn + 1) * (lastRow - firstRow + 1)) / 255;
    }

    /// <summary>The average brightness under and just around some lines: a small square is looked at every
    /// few units along them. Null when none of it is on the screen.</summary>
    public double? MeanAlong(IReadOnlyList<IReadOnlyList<PointD>> lines, double reach = 8)
    {
        double total = 0, count = 0;
        void Look(PointD point)
        {
            if (Mean(new RectD(point.X - reach, point.Y - reach, reach * 2, reach * 2)) is not { } here) return;
            total += here;
            count++;
        }
        foreach (var line in lines)
        {
            if (line.Count == 0) continue;
            Look(line[0]);
            for (var i = 1; i < line.Count; i++)
            {
                PointD from = line[i - 1], to = line[i];
                var steps = Math.Max(1, (int)Math.Ceiling(from.DistanceTo(to) / (reach * 2)));
                for (var step = 1; step <= steps; step++)
                {
                    var part = (double)step / steps;
                    Look(new PointD(from.X + (to.X - from.X) * part, from.Y + (to.Y - from.Y) * part));
                }
            }
        }
        return count > 0 ? total / count : null;
    }

    /// <summary>A small grey fingerprint of an area, to compare with the same area later. Empty when the
    /// area is not on the screen. It is far too coarse to read anything from.</summary>
    public IReadOnlyList<byte> Fingerprint(RectD area)
    {
        var shown = area.Intersect(new RectD(0, 0, ScreenSize.Width, ScreenSize.Height));
        if (shown.IsEmpty) return [];
        double width = shown.Width / FingerprintColumns, height = shown.Height / FingerprintRows;
        var print = new byte[FingerprintColumns * FingerprintRows];
        for (var index = 0; index < print.Length; index++)
        {
            int column = index % FingerprintColumns, row = index / FingerprintColumns;
            var part = new RectD(shown.X + width * column, shown.Y + height * row, width, height);
            print[index] = (byte)Math.Round((Mean(part) ?? 0) * 255, MidpointRounding.AwayFromZero);
        }
        return print;
    }

    private static int Cell(double place, int count, double length) => Math.Min(count - 1, Math.Max(0, (int)(place / (length / count))));
}
