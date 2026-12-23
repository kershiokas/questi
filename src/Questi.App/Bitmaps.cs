using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Questi.Core;

namespace Questi.App;

public static class Bitmaps
{
    public static WriteableBitmap From(Picture picture)
    {
        var bitmap = new WriteableBitmap(new PixelSize(picture.Width, picture.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        Fill(bitmap, picture);
        return bitmap;
    }

    public static void Fill(WriteableBitmap bitmap, Picture picture)
    {
        using var target = bitmap.Lock();
        var source = MemoryMarshal.Cast<uint, int>(picture.Pixels.AsSpan());
        for (var y = 0; y < picture.Height; y++)
            Marshal.Copy(source.Slice(y * picture.Width, picture.Width).ToArray(), 0, target.Address + y * target.RowBytes, picture.Width);
    }
}
