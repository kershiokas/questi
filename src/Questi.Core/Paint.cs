using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Questi.Core;

internal static class Paint
{
    public const int LabelHeight = 24;
    public const int Gap = 2;
    public const uint GapColor = 0xFF30353F;

    private static readonly SKColor Ink = new(0xFF, 0x3D, 0xDB);

    public static void On(Picture picture, Action<SKCanvas> work)
    {
        var pinned = GCHandle.Alloc(picture.Pixels, GCHandleType.Pinned);
        try
        {
            var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, pinned.AddrOfPinnedObject(), picture.Width * 4);
            work(surface.Canvas);
            surface.Canvas.Flush();
        }
        finally
        {
            pinned.Free();
        }
    }

    public static void Copy(Picture from, int fromLeft, int fromTop, Picture to, int left, int top, int width, int height)
    {
        for (var y = 0; y < height; y++)
            Array.Copy(from.Pixels, (fromTop + y) * from.Width + fromLeft, to.Pixels, (top + y) * to.Width + left, width);
    }

    public static void Label(SKCanvas canvas, int left, int top, int width, string label, bool marked)
    {
        using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(face, Math.Clamp(width / 13f, 11, 16));
        using var ground = new SKPaint { Color = marked ? new SKColor(0x7A, 0x2A, 0x2E) : new SKColor(0x1C, 0x1F, 0x25) };
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawRect(left, top, width, LabelHeight, ground);
        canvas.Save();
        canvas.ClipRect(new SKRect(left, top, left + width, top + LabelHeight));
        canvas.DrawText(label, left + 6, top + LabelHeight / 2f + font.Size * 0.36f, font, text);
        canvas.Restore();
    }

    public static void Path(SKCanvas canvas, IReadOnlyList<Vector2> points)
    {
        using var path = new SKPath();
        path.MoveTo(points[0].X, points[0].Y);
        foreach (var point in points.Skip(1)) path.LineTo(point.X, point.Y);
        foreach (var (color, width) in new[] { (SKColors.Black, 7f), (Ink, 4f) })
        {
            using var paint = new SKPaint
            {
                Color = color, StrokeWidth = width, IsStroke = true, IsAntialias = true,
                StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
            };
            canvas.DrawPath(path, paint);
        }
    }

    public static void Mark(SKCanvas canvas, Vector2 place)
    {
        foreach (var (color, radius) in new[] { (SKColors.Black, 8f), (Ink, 6f), (SKColors.White, 2f) })
        {
            using var paint = new SKPaint { Color = color, IsAntialias = true };
            canvas.DrawCircle(place.X, place.Y, radius, paint);
        }
    }

    public static string Seconds(double time) => time.ToString("0.000", CultureInfo.InvariantCulture) + " s";
}
