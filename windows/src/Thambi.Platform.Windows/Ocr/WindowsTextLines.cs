using System.Runtime.InteropServices.WindowsRuntime;
using Thambi.Core;
using Thambi.Core.Pointing;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Thambi.Platform.Windows.Ocr;

/// <summary>
/// Where the lines of text are in a question's own picture, so that a mark can fit the line it means
/// (MarkTextLines.swift). Windows.Media.Ocr reads it on this PC, in the languages of the Windows
/// profile. Only the places are used: the words are neither kept nor logged.
/// </summary>
public sealed class WindowsTextLines : ITextLineFinder
{
    private readonly OcrEngine? _engine = OcrEngine.TryCreateFromUserProfileLanguages();

    public async Task<IReadOnlyList<RectD>> FindAsync(ScreenCapture capture, CancellationToken cancellationToken)
    {
        if (_engine is null) return [];
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(capture.ImageData.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
        // A question's picture is far smaller than the largest one that can be read.
        if (Math.Max(decoder.PixelWidth, decoder.PixelHeight) > OcrEngine.MaxImageDimension || decoder.PixelWidth == 0 || decoder.PixelHeight == 0) return [];
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(cancellationToken).ConfigureAwait(false);
        var result = await _engine.RecognizeAsync(bitmap).AsTask(cancellationToken).ConfigureAwait(false);
        // On a tilted picture the places are those of the picture turned upright, which fit nothing here.
        if (Math.Abs(result.TextAngle ?? 0) > 1) return [];

        double across = capture.LogicalSize.Width / decoder.PixelWidth, down = capture.LogicalSize.Height / decoder.PixelHeight;
        var lines = new List<RectD>();
        foreach (var line in result.Lines)
        {
            RectD? whole = null;
            foreach (var word in line.Words)
            {
                var box = word.BoundingRect;
                var place = new RectD(box.X * across, box.Y * down, box.Width * across, box.Height * down);
                if (!place.IsEmpty) whole = whole?.Union(place) ?? place;
            }
            if (whole is { } found) lines.Add(found);
        }
        return lines;
    }
}
