using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using SkiaSharp;
using Thambi.Core.Design;
using Thambi.Core.Study;

namespace Thambi.Services.Rendering;

/// <summary>A drawn formula. Its measures are in logical units; the picture has the asked scale's pixels for each.</summary>
/// <param name="Baseline">From the top of the picture down to the line the letters stand on, to set it beside words.</param>
/// <param name="Readable">The formula as one line of text, for copying and for Narrator.</param>
public sealed record MathPicture(byte[] Png, double Width, double Height, double Baseline, string Readable);

/// <summary>
/// Draws a formula: fractions, roots, powers, sums with limits, matrices (MathView.swift). Every
/// piece is a box that hangs on the axis, the line where fraction bars and minus signs sit; a box is
/// measured once and drawn once. Portable, so formulas are drawn and looked at in tests.
/// </summary>
public static class MathRenderer
{
    public sealed record Options
    {
        public bool IsDark { get; init; } = true;
        /// <summary>The size of the letters.</summary>
        public double Size { get; init; } = 17;
        /// <summary>Pixels for each unit: the scale of the screen the formula is shown on.</summary>
        public double Scale { get; init; } = 1;
        /// <summary>A colour other than the app's own text, for high contrast.</summary>
        public (byte R, byte G, byte B)? Ink { get; init; }
    }

    private const double VerticalPadding = 6;
    /// <summary>A formula larger than this is damaged, not one to read.</summary>
    private const int MaximumSide = 16_384;
    private const double MaximumPixels = 16_000_000;

    /// <summary>
    /// The formula on a transparent background. Null when there is nothing to draw, when it would be
    /// too large, or when it holds words in a script whose letters join or move (Tamil, Hindi), which
    /// only Windows sets right: show <see cref="StudyMath.Linear"/> as text then.
    /// </summary>
    public static MathPicture? Render(string latex, Options? options = null)
    {
        options ??= new Options();
        var node = StudyMath.Parse(latex);
        var readable = StudyMath.Linear(node);
        if (CaptionRenderer.NeedsShaping(readable)) return null;
        var size = Math.Clamp(options.Size, 8, 120);
        var scale = Math.Clamp(options.Scale, 0.5, 8);
        // Leaning letters reach a little over their own edges.
        var side = 2 + size * 0.1;

        using var layout = new Layout(InkColor(options), scale);
        var box = layout.Lay(node, size);
        double width = Math.Ceiling((box.Width + side * 2) * scale), height = Math.Ceiling((box.Height + VerticalPadding * 2) * scale);
        if (box.Width <= 0 || width > MaximumSide || height > MaximumSide || width * height > MaximumPixels) return null;

        var axis = VerticalPadding + box.Above;
        using var bitmap = new SKBitmap(new SKImageInfo((int)width, (int)height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale((float)scale);
            box.Draw(canvas, side, axis);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MathPicture(data.ToArray(), width / scale, height / scale, axis + size * Layout.AxisHeight, readable);
    }

    private static SKColor InkColor(Options options)
    {
        var (r, g, b) = options.Ink ?? DesignTokens.Rgb(options.IsDark ? DesignTokens.TextPrimary.Dark : DesignTokens.TextPrimary.Light);
        return new SKColor(r, g, b);
    }

    /// <summary>A measured piece: how far it reaches above and below the axis, and how to draw it from its left edge.</summary>
    private sealed record Box(double Width, double Above, double Below, Action<SKCanvas, double, double> Draw)
    {
        public double Height => Above + Below;
        /// <summary>Top of the ink itself, where an accent goes: a line of text leaves room above small letters.</summary>
        public double InkAbove { get; init; } = Above;
    }

    // ---------------------------------------------------------------- layout

    private sealed class Layout(SKColor ink, double scale) : IDisposable
    {
        /// <summary>From the line the letters stand on up to the axis, for letters of size 1.</summary>
        public const double AxisHeight = 0.26;
        private const double LineAbove = 0.80, LineBelow = 0.24;

        private readonly Dictionary<(SKTypeface Face, double Size), SKFont> _fonts = [];
        private readonly SKPaint _fill = new() { IsAntialias = true, Color = ink };
        private readonly SKPaint _stroke = new() { IsAntialias = true, Color = ink, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round };

        private static readonly Box Empty = new(0, 0, 0, (_, _, _) => { });

        /// <summary>Powers and indices. Never larger than what they belong to.</summary>
        private static double Small(double size) => Math.Min(size, Math.Max(9, size * 0.7));
        /// <summary>What stands above and below a fraction bar.</summary>
        private static double Inner(double size) => Math.Min(size, Math.Max(10, size * 0.88));
        /// <summary>How thick a line is, in whole pixels.</summary>
        private double Rule(double size) => Math.Max(1, Math.Round(Math.Max(1, size * 0.055) * scale)) / scale;

        public Box Lay(MathNode node, double size) => node switch
        {
            MathNode.Text text => Letters(text.Value, text.Style, size),
            MathNode.Row row => InARow(row.Nodes, size),
            MathNode.Space space => new Box(size * space.Width, 0, 0, (_, _, _) => { }),
            MathNode.Fraction fraction => Fraction(Lay(fraction.Top, Inner(size)), Lay(fraction.Bottom, Inner(size)), size),
            MathNode.Binomial binomial => Bracketed("(", OnTop(Lay(binomial.Top, Inner(size)), Lay(binomial.Bottom, Inner(size)), size * 0.2), ")", size),
            MathNode.Root root => Root(Lay(root.Body, size), root.Index is { } index ? Lay(index, Small(size) * 0.8) : null, size),
            MathNode.Script { IsStacked: true } script => UnderAndOver(Lay(script.Base, size), Small(script.Sub, size), Small(script.Sup, size), size),
            // A prime is a full size sign that already stands high; made small and raised it would hardly be seen.
            MathNode.Script { Sup: MathNode.Text { Value: "′" or "′′" or "′′′" } prime } script => Beside(Lay(script.Base, size), Small(script.Sub, size), Lay(prime, size), size, isPrime: true),
            MathNode.Script script => Beside(Lay(script.Base, size), Small(script.Sub, size), Small(script.Sup, size), size),
            MathNode.Accent accent => Accented(Lay(accent.Base, size), accent.Mark, accent.Base is MathNode.Text { Style: MathStyle.Variable }, size),
            MathNode.Delimited delimited => Bracketed(delimited.Left, Lay(delimited.Body, size), delimited.Right, size),
            MathNode.Matrix matrix => Bracketed(matrix.Left, Table(matrix, size), matrix.Right, size),
            _ => Empty,
        };

        private Box? Small(MathNode? node, double size) => node is null ? null : Lay(node, Small(size));

        private Box InARow(IReadOnlyList<MathNode> all, double size)
        {
            // What prints nothing (\displaystyle) must not come between a sign and what it belongs to.
            var nodes = all.Where(node => node is not MathNode.Row { Nodes.Count: 0 }).ToArray();
            if (nodes.Length == 0) return Empty;
            var spaces = nodes.Select((_, index) => SpaceAround(nodes, index, size)).ToArray();
            var pieces = new List<(Box Box, double Left)>();
            var width = spaces[0].Before;
            for (var i = 0; i < nodes.Length; i++)
            {
                // Between two signs only the wider space counts.
                if (i > 0) width += Math.Max(spaces[i - 1].After, spaces[i].Before);
                var box = Lay(nodes[i], size);
                pieces.Add((box, width));
                width += box.Width;
            }
            width += spaces[^1].After;
            return new Box(width, pieces.Max(piece => piece.Box.Above), pieces.Max(piece => piece.Box.Below), (canvas, x, axis) =>
            {
                foreach (var (piece, left) in pieces) piece.Draw(canvas, x + left, axis);
            }) { InkAbove = pieces.Max(piece => piece.Box.InkAbove) };
        }

        /// <summary>Space before and after a sign or a name: more for a relation than for an operator.</summary>
        private static (double Before, double After) SpaceAround(IReadOnlyList<MathNode> nodes, int index, double size)
        {
            // The minus in "(−b" and "= −1" belongs to what follows it.
            var opens = index == 0 || StudyMath.OpensTerm(nodes[index - 1]);
            var next = index + 1 < nodes.Count ? nodes[index + 1] : null;
            switch (nodes[index])
            {
                case MathNode.Text { Style: MathStyle.Symbol, Value: "=" or "<" or ">" or "≤" or "≥" or "≠" or "≈" or "≡" or "≢" or "≃" or "≅" or "≪" or "≫" or "≐" or "∼" or "∝" or ":" or "∣"
                    or "→" or "⟶" or "←" or "↔" or "⇒" or "⇐" or "⇔" or "↦" or "↪" or "⇌" or "∈" or "∉" or "∋" or "⊂" or "⊄" or "⊆" or "⊃" or "⊇" or "⊢" or "⊨" or "⊥" or "∥" }:
                    return (size * 0.26, size * 0.26);
                case MathNode.Text { Style: MathStyle.Symbol, Value: "+" or "−" or "±" or "∓" or "×" or "·" or "÷" or "∗" or "⋆" or "∘" or "•" or "∪" or "∩" or "∧" or "∨" or "∖"
                    or "⊕" or "⊗" or "⊙" or "⋈" or "⋉" or "⋊" }:
                    return opens ? (0, 0) : (size * 0.18, size * 0.18);
                case MathNode.Text { Style: MathStyle.Symbol, Value: "," or ";" }:
                    return (0, next is null ? 0 : size * 0.16);
                case var name when IsTakenOfSomething(name):
                    var isBeforeBracket = next is null or MathNode.Delimited or MathNode.Text { Style: MathStyle.Symbol, Value: "(" or "[" };
                    return (opens ? 0 : size * 0.16, isBeforeBracket ? 0 : size * 0.16);
                default:
                    return (0, 0);
            }
        }

        /// <summary>"sin", "log₂", a sum or an integral: it stands before what it is taken of, "2 sin x" and not "2sinx".</summary>
        private static bool IsTakenOfSomething(MathNode node) => node switch
        {
            MathNode.Text { Style: MathStyle.Upright } name => StudyMath.Functions.Contains(name.Value),
            MathNode.Text sign => IsBig(sign.Value),
            MathNode.Script script => IsTakenOfSomething(script.Base),
            _ => false,
        };

        /// <summary>Signs that are larger than the letters around them.</summary>
        private static bool IsBig(string sign) => sign is "∑" or "∏" or "∫" or "∬" or "∭" or "∮" or "⋃" or "⋂";

        private Box Fraction(Box top, Box bottom, double size)
        {
            double width = Math.Max(top.Width, bottom.Width), side = size * 0.08, rule = Rule(size), gap = size * 0.12 + rule / 2;
            return new Box(width + side * 2, gap + top.Height, gap + bottom.Height, (canvas, x, axis) =>
            {
                top.Draw(canvas, x + side + (width - top.Width) / 2, axis - gap - top.Below);
                Line(canvas, x + side, x + side + width, axis, rule);
                bottom.Draw(canvas, x + side + (width - bottom.Width) / 2, axis + gap + bottom.Above);
            });
        }

        /// <summary>One over the other with nothing between them, the axis in the middle of the gap.</summary>
        private static Box OnTop(Box top, Box bottom, double gap)
        {
            var width = Math.Max(top.Width, bottom.Width);
            return new Box(width, gap / 2 + top.Height, gap / 2 + bottom.Height, (canvas, x, axis) =>
            {
                top.Draw(canvas, x + (width - top.Width) / 2, axis - gap / 2 - top.Below);
                bottom.Draw(canvas, x + (width - bottom.Width) / 2, axis + gap / 2 + bottom.Above);
            });
        }

        private Box Root(Box body, Box? index, double size)
        {
            double above = body.Above + size * 0.2, height = above + body.Below, lead = size * 0.6, rule = Rule(size);
            // The index stands on the short arm of the sign, however tall that is, and reaches a little over it.
            var before = index is null ? 0 : Math.Max(0, index.Width - size * 0.12);
            var indexBottom = index is null ? 0 : above - height * 0.52 - Small(size) * 0.16;
            var width = before + size * 0.62 + body.Width + size * 0.1;
            return new Box(width, index is null ? above : Math.Max(above, indexBottom + index.Height), body.Below, (canvas, x, axis) =>
            {
                index?.Draw(canvas, x, axis - indexBottom - index.Below);
                double left = x + before, top = axis - above, bar = OnPixels(top + rule / 2, rule);
                using var sign = new SKPath();
                sign.MoveTo(At(left + lead * 0.08, top + height * 0.58));
                sign.LineTo(At(left + lead * 0.3, top + height * 0.52));
                sign.LineTo(At(left + lead * 0.55, top + height - rule));
                sign.LineTo(At(left + lead * 0.95, bar));
                sign.LineTo(At(x + width, bar));
                Stroke(canvas, sign, rule);
                body.Draw(canvas, left + size * 0.62, axis);
            });
        }

        /// <summary>Limits under and over a sum.</summary>
        private static Box UnderAndOver(Box middle, Box? sub, Box? sup, double size)
        {
            double width = Math.Max(middle.Width, Math.Max(sub?.Width ?? 0, sup?.Width ?? 0)), gap = size * 0.06;
            var above = middle.Above + (sup is null ? 0 : gap + sup.Height);
            var below = middle.Below + (sub is null ? 0 : gap + sub.Height);
            return new Box(width + gap * 2, above, below, (canvas, x, axis) =>
            {
                var center = x + gap + width / 2;
                middle.Draw(canvas, center - middle.Width / 2, axis);
                sup?.Draw(canvas, center - sup.Width / 2, axis - middle.Above - gap - sup.Below);
                sub?.Draw(canvas, center - sub.Width / 2, axis + middle.Below + gap + sub.Above);
            });
        }

        /// <summary>A power above the line, an index below it. On something tall they go to its corners.</summary>
        private static Box Beside(Box letter, Box? sub, Box? sup, double size, bool isPrime = false)
        {
            // How far the middle of each is from the axis.
            double Distance(Box? script, Box? other, double reach)
            {
                if (script is null) return 0;
                var least = other is null ? Math.Max(size * 0.36, script.Height / 2 - size * 0.1) : (size * 0.12 + script.Height) / 2;
                return Math.Max(least, reach - size * 0.3);
            }
            double drop = Distance(sub, sup, letter.Below), start = letter.Width + size * 0.04;
            var rise = isPrime && sup is not null ? Math.Max(letter.Above, sup.Above) - sup.Height / 2 : Distance(sup, sub, letter.Above);
            var above = sup is null ? letter.Above : Math.Max(letter.Above, rise + sup.Height / 2);
            var below = sub is null ? letter.Below : Math.Max(letter.Below, drop + sub.Height / 2);
            return new Box(start + Math.Max(sub?.Width ?? 0, sup?.Width ?? 0), above, below, (canvas, x, axis) =>
            {
                letter.Draw(canvas, x, axis);
                sup?.Draw(canvas, x + start, axis - rise + (sup.Above - sup.Below) / 2);
                sub?.Draw(canvas, x + start, axis + drop + (sub.Above - sub.Below) / 2);
            });
        }

        /// <summary>A bar, hat, arrow, wave or dots over something. Drawn rather than written, so they fit any width.</summary>
        private Box Accented(Box body, string mark, bool leans, double size)
        {
            double rule = Rule(size), height = mark is "‾" ? rule : size * 0.14, above = body.InkAbove + size * 0.1 + height;
            return body with
            {
                Above = Math.Max(body.Above, above + rule),
                InkAbove = above,
                Draw = (canvas, x, axis) =>
                {
                    body.Draw(canvas, x, axis);
                    double center = x + body.Width / 2 + (leans ? size * 0.06 : 0), top = axis - above, bottom = top + height;
                    var width = mark is "→" ? Math.Max(body.Width, size * 0.55) : Math.Clamp(body.Width * 0.9, size * 0.36, size * 1.6);
                    double left = center - width / 2, right = center + width / 2;
                    using var path = new SKPath();
                    switch (mark)
                    {
                        case "‾":
                            Line(canvas, x + size * 0.04, x + body.Width - size * 0.02 + (leans ? size * 0.06 : 0), top + rule / 2, rule);
                            break;
                        case "→":
                            var middle = top + height / 2;
                            path.MoveTo(At(left, middle));
                            path.LineTo(At(right, middle));
                            path.MoveTo(At(right - size * 0.13, top));
                            path.LineTo(At(right, middle));
                            path.LineTo(At(right - size * 0.13, bottom));
                            break;
                        case "~":
                            path.MoveTo(At(left, bottom - rule));
                            path.CubicTo(At(left + width * 0.35, top - height * 0.5), At(left + width * 0.65, bottom + height * 0.5), At(right, top + rule));
                            break;
                        case "˙":
                            canvas.DrawCircle(At(center, bottom - size * 0.05), (float)(size * 0.055), _fill);
                            break;
                        case "¨":
                            canvas.DrawCircle(At(center - size * 0.12, bottom - size * 0.05), (float)(size * 0.055), _fill);
                            canvas.DrawCircle(At(center + size * 0.12, bottom - size * 0.05), (float)(size * 0.055), _fill);
                            break;
                        default:
                            path.MoveTo(At(left, bottom));
                            path.LineTo(At(center, top));
                            path.LineTo(At(right, bottom));
                            break;
                    }
                    Stroke(canvas, path, rule);
                },
            };
        }

        /// <summary>Rows of a matrix, cases or lines that belong together, with the axis in the middle.</summary>
        private Box Table(MathNode.Matrix matrix, double size)
        {
            var rows = matrix.Rows.Select(row => row.Select(cell => Lay(cell, size)).ToArray()).Where(row => row.Length > 0).ToArray();
            if (rows.Length == 0) return Empty;
            var hasBrackets = matrix.Left.Length + matrix.Right.Length > 0;
            var startsLeft = matrix.Left.Length == 0 || (matrix.Left == "{" && matrix.Right.Length == 0);
            double between = size * (hasBrackets ? 0.8 : 0.2), under = size * 0.4;
            var widths = Enumerable.Range(0, rows.Max(row => row.Length)).Select(column => rows.Max(row => column < row.Length ? row[column].Width : 0)).ToArray();
            var lines = rows.Select(row => (Above: row.Max(cell => cell.Above), Below: row.Max(cell => cell.Below))).ToArray();
            var height = lines.Sum(line => line.Above + line.Below) + under * (lines.Length - 1);
            return new Box(widths.Sum() + between * (widths.Length - 1), height / 2, height / 2, (canvas, x, axis) =>
            {
                var top = axis - height / 2;
                for (var row = 0; row < rows.Length; row++)
                {
                    var left = x;
                    for (var column = 0; column < rows[row].Length; column++)
                    {
                        var cell = rows[row][column];
                        cell.Draw(canvas, left + (startsLeft ? 0 : (widths[column] - cell.Width) / 2), top + lines[row].Above);
                        left += widths[column] + between;
                    }
                    top += lines[row].Above + lines[row].Below + under;
                }
            });
        }

        // ---------------------------------------------------------------- brackets

        /// <summary>Brackets as tall as what they hold, evenly above and below the axis.</summary>
        private Box Bracketed(string left, Box body, string right, double size)
        {
            if (left.Length + right.Length == 0) return body;
            double half = Math.Max(size * 0.55, Math.Max(body.Above, body.Below)), gap = size * 0.08, rule = Rule(size) * 1.15;
            double before = left.Length == 0 ? 0 : BracketWidth(left, size) + gap, after = right.Length == 0 ? 0 : BracketWidth(right, size) + gap;
            return new Box(before + body.Width + after, half, half, (canvas, x, axis) =>
            {
                if (left.Length > 0) Bracket(canvas, left, x, x + before - gap, axis - half, axis + half, rule);
                body.Draw(canvas, x + before, axis);
                if (right.Length > 0) Bracket(canvas, right, x + before + body.Width + gap, x + before + body.Width + after, axis - half, axis + half, rule);
            });
        }

        private static double BracketWidth(string bracket, double size) => bracket switch
        {
            "|" or "∣" => size * 0.1,
            "‖" => size * 0.22,
            "{" or "}" => size * 0.42,
            _ => size * 0.3,
        };

        private void Bracket(SKCanvas canvas, string bracket, double left, double right, double top, double bottom, double rule)
        {
            // The lines stay inside the box, also where they are widest.
            top += rule / 2;
            bottom -= rule / 2;
            var opens = bracket is "(" or "[" or "{" or "⟨" or "⌊" or "⌈";
            SKPoint Point(double across, double down) => At(opens ? left + across * (right - left) : right - across * (right - left), top + down * (bottom - top));
            using var path = new SKPath();
            switch (bracket)
            {
                case "(" or ")":
                    path.MoveTo(Point(0.85, 0));
                    path.CubicTo(Point(-0.05, 0.28), Point(-0.05, 0.72), Point(0.85, 1));
                    break;
                case "[" or "]":
                    path.MoveTo(Point(0.9, 0));
                    path.LineTo(Point(0.2, 0));
                    path.LineTo(Point(0.2, 1));
                    path.LineTo(Point(0.9, 1));
                    break;
                case "⌊" or "⌋":
                    path.MoveTo(Point(0.2, 0));
                    path.LineTo(Point(0.2, 1));
                    path.LineTo(Point(0.9, 1));
                    break;
                case "⌈" or "⌉":
                    path.MoveTo(Point(0.9, 0));
                    path.LineTo(Point(0.2, 0));
                    path.LineTo(Point(0.2, 1));
                    break;
                case "{" or "}":
                    path.MoveTo(Point(0.95, 0));
                    path.CubicTo(Point(0.1, 0.02), Point(0.95, 0.46), Point(0.05, 0.5));
                    path.CubicTo(Point(0.95, 0.54), Point(0.1, 0.98), Point(0.95, 1));
                    break;
                case "⟨" or "⟩":
                    path.MoveTo(Point(0.9, 0));
                    path.LineTo(Point(0.1, 0.5));
                    path.LineTo(Point(0.9, 1));
                    break;
                case "‖":
                    path.MoveTo(Point(0.2, 0));
                    path.LineTo(Point(0.2, 1));
                    path.MoveTo(Point(0.8, 0));
                    path.LineTo(Point(0.8, 1));
                    break;
                default:
                    path.MoveTo(Point(0.5, 0));
                    path.LineTo(Point(0.5, 1));
                    break;
            }
            Stroke(canvas, path, rule);
        }

        // ---------------------------------------------------------------- letters

        private Box Letters(string text, MathStyle style, double size)
        {
            var isBig = IsBig(text);
            var letterSize = isBig ? size * 1.5 : size;
            var runs = new List<(string Text, SKFont Font, double X)>();
            double advance = 0, width = 0, highest = 0, lowest = 0;
            foreach (var (piece, face) in Runs(text, style))
            {
                var font = FontOf(face, letterSize);
                runs.Add((piece, font, advance));
                var step = font.MeasureText(piece, out var bounds);
                width = Math.Max(width, advance + Math.Max(step, bounds.Right));
                highest = Math.Max(highest, -bounds.Top);
                lowest = Math.Max(lowest, bounds.Bottom);
                advance += step;
            }
            // Letters stand on their line. A sum or an integral has its middle on the axis, whatever the typeface.
            var baseline = isBig ? (highest - lowest) / 2 : letterSize * AxisHeight;
            double above = isBig ? highest - baseline + size * 0.04 : Math.Max(LineAbove * letterSize, highest) - baseline;
            double below = isBig ? lowest + baseline + size * 0.04 : Math.Max(LineBelow * letterSize, lowest) + baseline;
            return new Box(width, above, below, (canvas, x, axis) =>
            {
                foreach (var run in runs) canvas.DrawText(run.Text, (float)(x + run.X), (float)(axis + baseline), SKTextAlign.Left, run.Font, _fill);
            }) { InkAbove = highest - baseline };
        }

        private SKFont FontOf(SKTypeface face, double size)
        {
            if (!_fonts.TryGetValue((face, size), out var font))
                _fonts[(face, size)] = font = new SKFont(face, (float)size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            return font;
        }

        // Cambria comes with every Windows since Vista, and Cambria Math has the signs it lacks.
        private static readonly string[] Families = ["Cambria", "Cambria Math", "STIX Two Text", "Times New Roman"];
        private static readonly IReadOnlyList<SKTypeface> Upright = Faces(SKFontStyleWeight.Normal, SKFontStyleSlant.Upright);
        private static readonly IReadOnlyList<SKTypeface> Leaning = Faces(SKFontStyleWeight.Normal, SKFontStyleSlant.Italic);
        private static readonly IReadOnlyList<SKTypeface> Bold = Faces(SKFontStyleWeight.Bold, SKFontStyleSlant.Upright);
        private static readonly ConcurrentDictionary<(int Letter, MathStyle Style), SKTypeface> FaceOfLetter = new();

        /// <summary>The typefaces that are here. One that is not installed comes back as another, which is left out.</summary>
        private static IReadOnlyList<SKTypeface> Faces(SKFontStyleWeight weight, SKFontStyleSlant slant)
        {
            var faces = new List<SKTypeface>();
            foreach (var family in Families)
            {
                if (SKTypeface.FromFamilyName(family, weight, SKFontStyleWidth.Normal, slant) is { } face && face.FamilyName == family) faces.Add(face);
            }
            if (faces.Count == 0) faces.Add(SKTypeface.Default);
            return faces;
        }

        private static SKTypeface FaceFor(Rune letter, MathStyle style) => FaceOfLetter.GetOrAdd((letter.Value, style), static key =>
        {
            var faces = key.Style switch { MathStyle.Variable => Leaning, MathStyle.Bold => Bold, _ => Upright };
            return faces.FirstOrDefault(face => face.ContainsGlyph(key.Letter)) ?? SKFontManager.Default.MatchCharacter(key.Letter) ?? faces[0];
        });

        /// <summary>Pieces that one typeface can draw. A mark stays with the letter it belongs to.</summary>
        private static IReadOnlyList<(string Text, SKTypeface Face)> Runs(string text, MathStyle style)
        {
            var runs = new List<(string Text, SKTypeface Face)>();
            foreach (var read in text.EnumerateRunes())
            {
                // A line break or a tab inside \text{…} has no picture of its own.
                var letter = Rune.IsControl(read) || Rune.IsWhiteSpace(read) ? new Rune(' ') : read;
                var isMark = Rune.GetUnicodeCategory(letter) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;
                var face = isMark && runs.Count > 0 ? runs[^1].Face : FaceFor(letter, style);
                if (runs.Count > 0 && ReferenceEquals(runs[^1].Face, face)) runs[^1] = (runs[^1].Text + letter, face);
                else runs.Add((letter.ToString(), face));
            }
            return runs;
        }

        // ---------------------------------------------------------------- lines

        private static SKPoint At(double x, double y) => new((float)x, (float)y);

        /// <summary>The middle of a level line, moved so that its edges fall on whole pixels and it looks sharp.</summary>
        private double OnPixels(double middle, double thickness) => Math.Round((middle - thickness / 2) * scale) / scale + thickness / 2;

        private void Line(SKCanvas canvas, double left, double right, double middle, double thickness)
        {
            var y = OnPixels(middle, thickness);
            _stroke.StrokeWidth = (float)thickness;
            _stroke.StrokeCap = SKStrokeCap.Butt;
            canvas.DrawLine(At(left, y), At(right, y), _stroke);
        }

        private void Stroke(SKCanvas canvas, SKPath path, double thickness)
        {
            _stroke.StrokeWidth = (float)thickness;
            _stroke.StrokeCap = SKStrokeCap.Round;
            canvas.DrawPath(path, _stroke);
        }

        public void Dispose()
        {
            foreach (var font in _fonts.Values) font.Dispose();
            _fill.Dispose();
            _stroke.Dispose();
        }
    }
}
