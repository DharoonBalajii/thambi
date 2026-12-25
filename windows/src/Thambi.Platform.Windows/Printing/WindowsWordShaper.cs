using SkiaSharp;
using Thambi.Services.Rendering;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Printing;

/// <summary>
/// Joins and moves the letters of Tamil, Hindi, Urdu and their neighbours for a PDF, with Windows' own
/// Uniscribe: it says which signs of a font a word is written with, and where each goes. For one PDF
/// and one thread at a time.
/// </summary>
internal sealed class WindowsWordShaper : IWordShaper, IDisposable
{
    private sealed class Font(IntPtr handle)
    {
        public IntPtr Handle { get; } = handle;
        /// <summary>Uniscribe keeps what it read of the font here.</summary>
        public IntPtr Cache;
    }

    private readonly IntPtr _dc = CreateCompatibleDC(IntPtr.Zero);
    private readonly Dictionary<(string Family, bool IsBold, bool IsItalic), Font> _fonts = [];
    private IntPtr _firstFont;

    public ShapedWord? Shape(string word, SKTypeface face, bool isRightToLeft)
    {
        // One unit of the font is one dot, so nothing is rounded.
        var units = face.UnitsPerEm;
        if (_dc == IntPtr.Zero || word.Length == 0 || units <= 0 || FontFor(face, units) is not { } font) return null;
        var selected = SelectObject(_dc, font.Handle);
        if (_firstFont == IntPtr.Zero) _firstFont = selected;

        // The numbers of the signs only mean something in the font Skia writes into the PDF.
        var first = new ushort[1];
        if (GetGlyphIndices(_dc, word, 1, first, GGI_MARK_NONEXISTING_GLYPHS) != 1 || first[0] != face.GetGlyph(word[0])) return null;

        var items = new SCRIPT_ITEM[word.Length + 2];
        uint control = 0;
        var state = (ushort)(isRightToLeft ? 1 : 0);
        if (ScriptItemize(word, word.Length, items.Length - 1, ref control, ref state, items, out var count) != 0) return null;

        var signs = new List<ushort>();
        var places = new List<SKPoint>();
        var letters = new List<int>();
        double pen = 0;
        for (var step = 0; step < count; step++)
        {
            // From left to right on the paper: the last part of an Urdu word comes first.
            var item = isRightToLeft ? count - 1 - step : step;
            var start = items[item].CharacterPosition;
            var length = items[item + 1].CharacterPosition - start;
            var analysis = items[item].Analysis;
            var room = length * 3 + 32;
            var glyphs = new ushort[room];
            var clusters = new ushort[length];
            var attributes = new ushort[room];
            if (ScriptShape(_dc, ref font.Cache, word.Substring(start, length), length, room, ref analysis, glyphs, clusters, attributes, out var found) != 0) return null;
            var advances = new int[found];
            var offsets = new GOFFSET[found];
            if (ScriptPlace(_dc, ref font.Cache, glyphs, found, attributes, ref analysis, advances, offsets, out _) != 0) return null;
            for (var i = 0; i < found; i++)
            {
                signs.Add(glyphs[i]);
                // Windows counts upwards, Skia downwards.
                places.Add(new SKPoint((float)((pen + offsets[i].X) / units), -(float)offsets[i].Y / units));
                letters.Add(start + LetterOf(clusters, i));
                pen += advances[i];
            }
        }
        return new ShapedWord([.. signs], [.. places], [.. letters], (float)(pen / units));
    }

    /// <summary>
    /// The letter a sign begins with. Windows gives it the other way round, the first sign of each
    /// letter: rising numbers, and falling ones in Urdu.
    /// </summary>
    private static int LetterOf(ushort[] clusters, int sign)
    {
        var isRising = clusters[^1] >= clusters[0];
        var letter = 0;
        for (var i = 1; i < clusters.Length; i++)
            if (clusters[i] != clusters[letter] && (isRising ? clusters[i] <= sign : clusters[i] >= sign)) letter = i;
        return letter;
    }

    private Font? FontFor(SKTypeface face, int units)
    {
        var key = (face.FamilyName, face.IsBold, face.IsItalic);
        if (_fonts.TryGetValue(key, out var known)) return known;
        var handle = CreateFont(-units, 0, 0, 0, face.IsBold ? 700 : 400, face.IsItalic ? 1u : 0u, 0, 0, 1 /* any script */, 0, 0, 0, 0, face.FamilyName);
        return handle == IntPtr.Zero ? null : (_fonts[key] = new Font(handle));
    }

    public void Dispose()
    {
        if (_firstFont != IntPtr.Zero) SelectObject(_dc, _firstFont);
        foreach (var font in _fonts.Values)
        {
            ScriptFreeCache(ref font.Cache);
            DeleteObject(font.Handle);
        }
        _fonts.Clear();
        if (_dc != IntPtr.Zero) DeleteDC(_dc);
    }
}
