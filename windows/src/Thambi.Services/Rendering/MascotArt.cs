using SkiaSharp;

namespace Thambi.Services.Rendering;

/// <summary>
/// Thambi's face, drawn from the same numbers as ThambiMascot.swift so the Windows mascot, tray
/// icon and app icon are the same shape as on the Mac: a rounded square whose top-left corner stays
/// sharp (it is a cursor), corner radius 0.30 of the width, two pill eyes centred at 0.37 and 0.65
/// across and 0.50 down, each 0.115 wide and 0.25 tall. Drawn in code: no image files to license.
/// Closed eyes are two gentle arcs that hang down. They mean Thambi is not looking, because the
/// student switched "Thambi can see my screen" off.
/// </summary>
public static class MascotArt
{
    public const float CornerRadiusRatio = 0.30f;
    public const float LeftEyeCenterX = 0.37f;
    public const float RightEyeCenterX = 0.65f;
    public const float EyeCenterY = 0.50f;
    public const float EyeWidthRatio = 0.115f;
    public const float EyeHeightRatio = 0.25f;

    /// <summary>A closed eye: its box and the weight of its line, as shares of the head's width.</summary>
    public const float ClosedEyeWidthRatio = 0.15f;
    public const float ClosedEyeHeightRatio = 0.07f;
    public const float ClosedEyeWeightRatio = 0.075f;

    /// <summary>The head outline: sharp top-left corner, the other three rounded.</summary>
    public static SKPath HeadPath(SKRect rect)
    {
        var radius = rect.Width * CornerRadiusRatio;
        var path = new SKPath();
        path.MoveTo(rect.Left, rect.Top);
        path.ArcTo(new SKPoint(rect.Right, rect.Top), new SKPoint(rect.Right, rect.Bottom), radius);
        path.ArcTo(new SKPoint(rect.Right, rect.Bottom), new SKPoint(rect.Left, rect.Bottom), radius);
        path.ArcTo(new SKPoint(rect.Left, rect.Bottom), new SKPoint(rect.Left, rect.Top), radius);
        path.Close();
        return path;
    }

    public static SKRect EyeRect(SKRect head, float centerXRatio, float heightScale = 1)
    {
        var width = head.Width * EyeWidthRatio;
        var height = Math.Max(head.Height * 0.035f, head.Height * EyeHeightRatio * heightScale);
        var centerX = head.Left + head.Width * centerXRatio;
        var centerY = head.Top + head.Height * EyeCenterY;
        return new SKRect(centerX - width / 2, centerY - height / 2, centerX + width / 2, centerY + height / 2);
    }

    /// <summary>The line of a closed eye, from corner to corner.</summary>
    public static SKPath ClosedEyePath(SKRect head, float centerXRatio)
    {
        var width = head.Width * ClosedEyeWidthRatio;
        var height = head.Height * ClosedEyeHeightRatio;
        var centerX = head.Left + head.Width * centerXRatio;
        var top = head.Top + head.Height * EyeCenterY - height / 2;
        var path = new SKPath();
        path.MoveTo(centerX - width / 2, top);
        path.QuadTo(centerX, top + height * 1.3f, centerX + width / 2, top);
        return path;
    }

    /// <summary>The pen for closed eyes. The least weight keeps the line readable where the whole face
    /// is a few pixels wide.</summary>
    private static SKPaint ClosedEyePen(SKRect head, float leastWeight) => new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = Math.Max(leastWeight, head.Width * ClosedEyeWeightRatio),
        StrokeCap = SKStrokeCap.Round,
    };

    /// <summary>Draws the face: the head in <paramref name="headColor"/>, eyes in <paramref name="eyeColor"/>.
    /// Closed eyes have one shape, whatever Thambi is doing: they don't grow while it listens.</summary>
    public static void Draw(SKCanvas canvas, SKRect head, SKColor headColor, SKColor eyeColor, float eyeHeightScale = 1, float eyeOffsetX = 0, bool eyesClosed = false)
    {
        using var headPaint = new SKPaint { IsAntialias = true, Color = headColor, Style = SKPaintStyle.Fill };
        using var path = HeadPath(head);
        canvas.DrawPath(path, headPaint);

        if (eyesClosed)
        {
            using var pen = ClosedEyePen(head, leastWeight: 1.2f);
            pen.Color = eyeColor;
            foreach (var centerX in new[] { LeftEyeCenterX, RightEyeCenterX })
            {
                using var closedEye = ClosedEyePath(head, centerX);
                canvas.DrawPath(closedEye, pen);
            }
            return;
        }

        using var eyePaint = new SKPaint { IsAntialias = true, Color = eyeColor, Style = SKPaintStyle.Fill };
        foreach (var centerX in new[] { LeftEyeCenterX, RightEyeCenterX })
        {
            var eye = EyeRect(head, centerX, eyeHeightScale);
            eye.Offset(head.Width * eyeOffsetX, 0);
            canvas.DrawRoundRect(eye, eye.Width / 2, eye.Width / 2, eyePaint);
        }
    }

    /// <summary>A square icon (tray, app icon) with the eyes cut out, PNG bytes.</summary>
    public static byte[] IconPng(int size, SKColor color, bool eyesClosed = false)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            var inset = size * 0.08f;
            Draw(canvas, new SKRect(inset, inset, size - inset, size - inset), color, SKColors.Transparent);
            // Eyes as holes: draw them again with Clear blending.
            var head = new SKRect(inset, inset, size - inset, size - inset);
            using var hole = eyesClosed ? ClosedEyePen(head, leastWeight: size * 0.075f) : new SKPaint { IsAntialias = true };
            hole.BlendMode = SKBlendMode.Clear;
            foreach (var centerX in new[] { LeftEyeCenterX, RightEyeCenterX })
            {
                if (eyesClosed)
                {
                    using var closedEye = ClosedEyePath(head, centerX);
                    canvas.DrawPath(closedEye, hole);
                    continue;
                }
                var eye = EyeRect(head, centerX);
                canvas.DrawRoundRect(eye, eye.Width / 2, eye.Width / 2, hole);
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
