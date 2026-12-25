using System.Globalization;
using System.Text;
using SkiaSharp;
using Thambi.Core.Notes;
using Thambi.Core.Study;

namespace Thambi.Services.Rendering;

/// <summary>
/// The signs of one word, from left to right, for a type size of 1. <paramref name="Letters"/> says for
/// each sign with which character of the word its letter begins.
/// </summary>
public sealed record ShapedWord(ushort[] Signs, SKPoint[] Places, int[] Letters, float Width);

/// <summary>Joins and moves letters the way Tamil, Hindi and Urdu are written. Skia draws them one by one.</summary>
public interface IWordShaper
{
    /// <summary>Null when it can't: the letters are then drawn one by one.</summary>
    ShapedWord? Shape(string word, SKTypeface face, bool isRightToLeft);
}

/// <summary>
/// A note as an A4 PDF, to print or hand in: headings, lists, tables, code and page numbers
/// (NotePDF.swift). The text stays text, so it can be selected and searched, and letters the font
/// doesn't have come from Windows' other fonts. Links stay links. Pictures aren't part of it.
/// </summary>
public static class NotePdf
{
    /// <summary>Takes a moment for a long note, so call it off the page's thread. The colours are ink on white paper, also in the dark theme.</summary>
    public static byte[] Make(string markdown, string title, IWordShaper? shaper = null)
    {
        using var stream = new MemoryStream();
        var about = SKDocumentPdfMetadata.Default;
        about.Title = title;
        about.Creator = "Thambi";
        about.Creation = DateTime.Now;
        using (var document = SKDocument.CreatePdf(stream, about))
        {
            var paper = new Paper(document, shaper);
            foreach (var block in NoteBlocks.Blocks(NotePdfRules.WithReadableFormulas(markdown))) paper.Add(block);
            paper.Finish();
            document.Close();
        }
        return stream.ToArray();
    }

    private sealed record Look(float Size, SKColor Color, bool IsBold = false, bool IsItalic = false, bool IsCode = false, string? Link = null);

    /// <summary>A word, a part of one, or the space between two: what one font draws without a break.</summary>
    private sealed record Piece(string Text, SKTypeface Face, Look Look, float Width, TextSide Side, ShapedWord? Shaped)
    {
        public bool IsSpace => string.IsNullOrWhiteSpace(Text);
    }

    /// <summary>Writes from the top of a page to its end, and goes on with the next.</summary>
    private sealed class Paper(SKDocument document, IWordShaper? shaper)
    {
        private const float Right = NotePdfRules.PageWidth - NotePdfRules.Margin, Bottom = NotePdfRules.PageHeight - NotePdfRules.Margin;
        private const float FullWidth = Right - NotePdfRules.Margin;
        /// <summary>No word is this long. A longer one is drawn in parts, so odd text can't keep the app busy.</summary>
        private const int MaximumPieceLength = 200;

        private static readonly SKColor Ink = new(26, 26, 26), PaleInk = new(115, 115, 115), Hairline = new(204, 204, 204), CodeGround = new(244, 244, 244);

        // The faces belong to Skia's own list of fonts, so they are not disposed here.
        private readonly Dictionary<(string Family, bool IsBold, bool IsItalic), SKTypeface> _faces = [];
        private readonly Dictionary<(int Letter, bool IsBold, bool IsItalic), SKTypeface?> _otherFaces = [];
        private SKCanvas? _canvas;
        private int _pageNumber;
        /// <summary>How far down the page is written.</summary>
        private float _y;
        private int _lastNumber;

        public void Finish()
        {
            if (_canvas is null) StartPage();
            EndPage();
        }

        private SKCanvas StartPage()
        {
            _canvas = document.BeginPage(NotePdfRules.PageWidth, NotePdfRules.PageHeight);
            _pageNumber++;
            _y = NotePdfRules.Margin;
            return _canvas;
        }

        private void EndPage()
        {
            if (_canvas is null) return;
            var number = Pieces([new NoteRun(_pageNumber.ToString(CultureInfo.InvariantCulture))], new Look(9, PaleInk));
            _y = NotePdfRules.PageHeight - NotePdfRules.Margin * 0.75f;
            Draw(_canvas, number, (NotePdfRules.PageWidth - WidthOf(number)) / 2, Right, 13, startsRight: false);
            document.EndPage();
            _canvas = null;
        }

        /// <summary>The page to write on, with room for something that must not be cut.</summary>
        private SKCanvas MakeRoom(float height)
        {
            if (_canvas is not null && _y + height <= Bottom) return _canvas;
            EndPage();
            return StartPage();
        }

        /// <summary>Space above a block, which a new page doesn't need.</summary>
        private void Space(float height)
        {
            if (_canvas is not null && _y > NotePdfRules.Margin) _y += height;
        }

        // ---------------------------------------------------------------- blocks

        public void Add(NoteBlock block)
        {
            // The numbers go on after code, a formula or points in between, and start again after anything else.
            var number = block switch
            {
                NoteBlock.Numbered => _lastNumber + 1,
                NoteBlock.Bullet or NoteBlock.Code or NoteBlock.Formula => _lastNumber,
                _ => 0,
            };
            switch (block)
            {
                case NoteBlock.Heading heading:
                    Space(heading.Level <= 1 ? 14 : 12);
                    var size = NotePdfRules.HeadingSize(heading.Level);
                    // A heading is not left alone at the end of a page.
                    MakeRoom(size * 1.4f + NotePdfRules.BodySize * 3);
                    Write(Pieces(heading.Runs, new Look(size, Ink, IsBold: true)));
                    _y += 4;
                    break;
                case NoteBlock.Paragraph paragraph:
                    Space(6);
                    Write(Pieces(paragraph.Runs, Body));
                    break;
                case NoteBlock.Bullet bullet:
                    Space(3);
                    Write(Pieces(bullet.Runs, Body), indent: 18, marker: "•");
                    break;
                case NoteBlock.Numbered numbered:
                    Space(3);
                    Write(Pieces(numbered.Runs, Body), indent: 22, marker: string.Create(CultureInfo.InvariantCulture, $"{number}."));
                    break;
                case NoteBlock.Quote quote:
                    Space(6);
                    Write(Pieces(quote.Runs, Body with { Color = PaleInk }), indent: 14, hasBar: true);
                    break;
                case NoteBlock.Code code:
                    Space(8);
                    // Every line on its own: spaces at the start of a line belong to the code.
                    foreach (var line in code.Text.Replace("\t", "    ").Split('\n'))
                        Write(Pieces([new NoteRun(line.Length == 0 ? " " : line)], new Look(9.5f, Ink, IsCode: true)), indent: 8, isCode: true);
                    _y += 4;
                    break;
                case NoteBlock.Formula formula:
                    Space(8);
                    Write(Pieces([new NoteRun(StudyMath.Linear(StudyMath.Parse(formula.Text)))], Body with { Size = NotePdfRules.BodySize + 1 }), isCentred: true);
                    _y += 4;
                    break;
                case NoteBlock.Divider:
                    Space(10);
                    Rule(MakeRoom(2), Right);
                    _y += 6;
                    break;
                case NoteBlock.Table table:
                    Space(8);
                    WriteTable(table.Rows);
                    _y += 4;
                    break;
            }
            _lastNumber = number;
        }

        private static Look Body => new(NotePdfRules.BodySize, Ink);

        private void WriteTable(IReadOnlyList<IReadOnlyList<string>> rows)
        {
            const float padding = 5, size = 10;
            var columns = rows.Count == 0 ? 0 : rows[0].Count;
            if (columns == 0) return;
            if (columns > NotePdfRules.MaximumColumns)
            {
                foreach (var row in rows) Write(Pieces(NoteBlocks.Runs(string.Join("; ", row.Where(cell => cell.Length > 0))), Body));
                return;
            }
            var cells = rows.Select((row, index) => row.Select(cell => Pieces(NoteBlocks.Runs(cell), new Look(size, Ink, IsBold: index == 0))).ToList()).ToList();
            var needed = Enumerable.Range(0, columns).Select(column => cells.Max(row => WidthOf(row[column])) + padding * 2 + 1).ToList();
            var widths = NotePdfRules.ColumnWidths(needed, FullWidth);
            var end = NotePdfRules.Margin + widths.Sum();
            for (var index = 0; index < cells.Count; index++)
            {
                var row = cells[index];
                var lines = row.Select((cell, column) => Broken(cell, widths[column] - padding * 2)).ToList();
                var heights = Enumerable.Range(0, lines.Max(cell => cell.Count)).Select(line => lines.Where(cell => line < cell.Count).Max(cell => HeightOf(cell[line], size))).ToList();
                // A row stays in one piece when it fits on a page.
                var whole = heights.Sum() + padding * 2;
                var canvas = MakeRoom(whole <= Bottom - NotePdfRules.Margin ? whole : heights[0] + padding * 2);
                if (index == 0 || _y == NotePdfRules.Margin) Rule(canvas, end);
                _y += padding;
                for (var line = 0; line < heights.Count; line++)
                {
                    canvas = MakeRoom(heights[line]);
                    var x = NotePdfRules.Margin;
                    for (var column = 0; column < columns; column++)
                    {
                        if (line < lines[column].Count)
                            Draw(canvas, lines[column][line], x + padding, x + widths[column] - padding, heights[line], StartsRight(row[column]));
                        x += widths[column];
                    }
                    _y += heights[line];
                }
                _y += padding;
                Rule(canvas, end);
            }
        }

        // ---------------------------------------------------------------- lines

        private void Write(IReadOnlyList<Piece> text, float indent = 0, string? marker = null, bool hasBar = false, bool isCode = false, bool isCentred = false)
        {
            var startsRight = !isCode && StartsRight(text);
            float left = NotePdfRules.Margin + (startsRight ? 0 : indent), right = Right - (startsRight || isCode ? indent : 0);
            var lines = Broken(text, right - left);
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var height = HeightOf(line, line[0].Look.Size);
                var canvas = MakeRoom(height);
                // A hair more, so that no white line shows between two lines of code.
                if (isCode) Fill(canvas, new SKRect(NotePdfRules.Margin, _y - 0.2f, Right, _y + height + 0.2f), CodeGround);
                if (hasBar) Fill(canvas, startsRight ? new SKRect(Right - 2, _y, Right, _y + height) : new SKRect(NotePdfRules.Margin, _y, NotePdfRules.Margin + 2, _y + height), Hairline);
                if (index == 0 && marker is not null)
                {
                    var sign = Pieces([new NoteRun(marker)], Body with { Color = PaleInk });
                    if (startsRight) Draw(canvas, sign, right + 4, Right, height, startsRight: true);
                    else Draw(canvas, sign, NotePdfRules.Margin + 2, left, height, startsRight: false);
                }
                var spare = isCentred ? Math.Max(0, (right - left - WidthOf(line)) / 2) : 0;
                Draw(canvas, line, left + spare, right - spare, height, startsRight);
                _y += height;
            }
        }

        private static bool StartsRight(IReadOnlyList<Piece> text) => NotePdfRules.ReadsFromTheRight(string.Concat(text.Select(piece => piece.Text)));

        private static float WidthOf(IReadOnlyList<Piece> line) => line.Sum(piece => piece.Width);

        /// <summary>Into lines no wider than the paper. A word that is wider than a whole line is cut between two letters.</summary>
        private List<List<Piece>> Broken(IReadOnlyList<Piece> text, float width)
        {
            var lines = new List<List<Piece>>();
            var line = new List<Piece>();
            float written = 0;
            void EndLine()
            {
                // The space at which the line was broken takes no room.
                while (line.Count > 1 && line[^1].IsSpace) line.RemoveAt(line.Count - 1);
                lines.Add(line);
                line = [];
                written = 0;
            }
            var index = 0;
            while (index < text.Count)
            {
                if (text[index].IsSpace)
                {
                    line.Add(text[index]);
                    written += text[index].Width;
                    index++;
                    continue;
                }
                // What stands together stays together, also when a part of it is bold.
                var end = index;
                float word = 0;
                while (end < text.Count && !text[end].IsSpace) word += text[end++].Width;
                if (word > width - written && line.Exists(piece => !piece.IsSpace)) EndLine();
                var parts = text.Skip(index).Take(end - index);
                if (word > width - written) parts = parts.SelectMany(part => Letters(part, width));
                foreach (var piece in parts)
                {
                    if (piece.Width > width - written && line.Count > 0) EndLine();
                    line.Add(piece);
                    written += piece.Width;
                }
                index = end;
            }
            if (line.Count > 0) EndLine();
            return lines;
        }

        /// <summary>A piece of a word that is too wide, letter by letter. A shorter piece stays whole.</summary>
        private IEnumerable<Piece> Letters(Piece piece, float width)
        {
            if (piece.Width <= width) return [piece];
            var letters = new List<Piece>();
            var elements = StringInfo.GetTextElementEnumerator(piece.Text);
            while (elements.MoveNext()) letters.Add(NewPiece(elements.GetTextElement(), piece.Face, piece.Look));
            return letters;
        }

        /// <summary>Tamil and Hindi letters reach further up and down than Latin ones, and get the room.</summary>
        private static float HeightOf(IReadOnlyList<Piece> line, float size)
        {
            var (ascent, descent) = Reach(line);
            return Math.Max(size * 1.42f, ascent + descent + 2);
        }

        private static (float Ascent, float Descent) Reach(IReadOnlyList<Piece> line)
        {
            float ascent = 0, descent = 0;
            foreach (var (face, look) in line.Select(piece => (piece.Face, piece.Look)).Distinct())
            {
                using var font = Font(face, look);
                var metrics = font.Metrics;
                ascent = Math.Max(ascent, -metrics.Ascent);
                descent = Math.Max(descent, metrics.Descent);
            }
            return (ascent, descent);
        }

        private void Draw(SKCanvas canvas, IReadOnlyList<Piece> line, float left, float right, float height, bool startsRight)
        {
            var (ascent, descent) = Reach(line);
            var baseline = _y + (height + ascent - descent) / 2;
            var x = startsRight ? right - WidthOf(line) : left;
            var order = NotePdfRules.VisualOrder(line.Select(part => part.Side).ToList(), startsRight);
            for (var i = 0; i < order.Count; i++)
            {
                var piece = line[order[i]];
                // Words beside each other in one font go into the PDF as one text, as copying expects.
                while (i + 1 < order.Count && IsOneText(piece, line[order[i + 1]]))
                {
                    var next = line[order[++i]];
                    piece = piece with { Text = piece.Text + next.Text, Width = piece.Width + next.Width };
                }
                using var font = Font(piece.Face, piece.Look);
                using var paint = new SKPaint { Color = piece.Look.Color, IsAntialias = true };
                if (piece.Shaped is { } shaped) DrawShaped(canvas, piece.Text, shaped, x, baseline, font, paint);
                else canvas.DrawText(piece.Text, x, baseline, SKTextAlign.Left, font, paint);
                if (piece.Look.Link is { } link)
                {
                    Fill(canvas, new SKRect(x, baseline + 1, x + piece.Width, baseline + 1.6f), piece.Look.Color);
                    canvas.DrawUrlAnnotation(new SKRect(x, baseline - ascent, x + piece.Width, baseline + descent), link)?.Dispose();
                }
                x += piece.Width;
            }
        }

        private static bool IsOneText(Piece piece, Piece next) =>
            piece.Shaped is null && next.Shaped is null && piece.Side != TextSide.Right && next.Side != TextSide.Right && ReferenceEquals(piece.Face, next.Face) && piece.Look == next.Look;

        /// <summary>The letters go into the PDF beside the signs, so that searching and copying find the word.</summary>
        private static void DrawShaped(SKCanvas canvas, string word, ShapedWord shaped, float x, float baseline, SKFont font, SKPaint paint)
        {
            var letters = Encoding.UTF8.GetBytes(word);
            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocatePositionedTextRun(font, shaped.Signs.Length, letters.Length);
            run.SetGlyphs(shaped.Signs);
            run.SetPositions(shaped.Places.Select(place => new SKPoint(place.X * font.Size, place.Y * font.Size)).ToArray());
            run.SetText(letters);
            run.SetClusters(shaped.Letters.Select(index => (uint)Encoding.UTF8.GetByteCount(word.AsSpan(0, index))).ToArray());
            using var blob = builder.Build();
            if (blob is not null) canvas.DrawText(blob, x, baseline, paint);
        }

        private void Rule(SKCanvas canvas, float end) => Fill(canvas, new SKRect(NotePdfRules.Margin, _y, end, _y + 0.6f), Hairline);

        private static void Fill(SKCanvas canvas, SKRect place, SKColor color)
        {
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(place, paint);
        }

        // ---------------------------------------------------------------- type

        private List<Piece> Pieces(IReadOnlyList<NoteRun> runs, Look look)
        {
            var pieces = new List<Piece>();
            foreach (var run in runs)
            {
                var own = look with
                {
                    Size = run.IsCode && !look.IsCode ? look.Size * 0.9f : look.Size,
                    IsBold = look.IsBold || run.IsBold, IsItalic = look.IsItalic || run.IsItalic, IsCode = look.IsCode || run.IsCode, Link = run.Link,
                };
                var usual = Face(own);
                var text = new StringBuilder();
                var face = usual;
                bool isSpace = false, isJoined = false;
                void EndPiece()
                {
                    if (text.Length > 0) pieces.Add(NewPiece(text.ToString(), face, own));
                    text.Clear();
                }
                foreach (var rune in run.Text.EnumerateRunes())
                {
                    if (Rune.IsControl(rune)) continue;
                    // Vowel signs and joiners belong to the letter before them.
                    var belongs = text.Length > 0 && !isSpace && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;
                    if (!belongs)
                    {
                        var isSpaceNow = Rune.IsWhiteSpace(rune);
                        var isJoinedNow = CaptionRenderer.NeedsShaping(rune.ToString());
                        var faceNow = isSpaceNow ? usual : usual.ContainsGlyph(rune.Value) ? usual : text.Length > 0 && !isSpace && face.ContainsGlyph(rune.Value) ? face : OtherFace(rune.Value, own) ?? usual;
                        if (isSpaceNow != isSpace || isJoinedNow != isJoined || !ReferenceEquals(faceNow, face) || text.Length >= MaximumPieceLength) EndPiece();
                        (isSpace, isJoined, face) = (isSpaceNow, isJoinedNow, faceNow);
                    }
                    text.Append(rune.ToString());
                }
                EndPiece();
            }
            return pieces;
        }

        private Piece NewPiece(string text, SKTypeface face, Look look)
        {
            var side = NotePdfRules.SideOf(text);
            if (side == TextSide.Either && text.Any(char.IsDigit)) side = TextSide.Left;
            if (shaper is not null && CaptionRenderer.NeedsShaping(text) && shaper.Shape(text, face, side == TextSide.Right) is { Signs.Length: > 0 } shaped)
                return new Piece(text, face, look, shaped.Width * look.Size, side, shaped);
            using var font = Font(face, look);
            return new Piece(text, face, look, font.MeasureText(text), side, null);
        }

        private static SKFont Font(SKTypeface face, Look look) => new(face, look.Size) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };

        private SKTypeface Face(Look look)
        {
            var key = (look.IsCode ? "Consolas" : "Segoe UI", look.IsBold, look.IsItalic);
            if (_faces.TryGetValue(key, out var known)) return known;
            using var style = Style(look);
            return _faces[key] = SKTypeface.FromFamilyName(key.Item1, style) ?? SKTypeface.Default;
        }

        /// <summary>Another font on this PC that has the letter. Asking Windows is slow, so the answer is kept.</summary>
        private SKTypeface? OtherFace(int letter, Look look)
        {
            var key = (letter, look.IsBold, look.IsItalic);
            if (_otherFaces.TryGetValue(key, out var known)) return known;
            using var style = Style(look);
            return _otherFaces[key] = SKFontManager.Default.MatchCharacter("Segoe UI", style, null, letter);
        }

        private static SKFontStyle Style(Look look) =>
            new(look.IsBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, look.IsItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
    }
}
