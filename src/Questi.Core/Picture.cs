using System.Runtime.InteropServices;
using SkiaSharp;

namespace Questi.Core;

public sealed class Picture(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public uint[] Pixels { get; } = new uint[width * height];

    public void SavePng(string path)
    {
        using var bitmap = ToBitmap();
        var fresh = $"{path}.{Guid.NewGuid():N}.new";
        using (var file = File.Create(fresh)) bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
        File.Move(fresh, path, true);
    }

    public byte[] ToPng()
    {
        using var bitmap = ToBitmap();
        using var memory = new MemoryStream();
        bitmap.Encode(memory, SKEncodedImageFormat.Png, 100);
        return memory.ToArray();
    }

    public static Picture From(SKBitmap bitmap, Crop crop, int width, int height)
    {
        var picture = new Picture(width, height);
        Paint.On(picture, canvas =>
        {
            canvas.Clear(new SKColor(0x14, 0x16, 0x1A));
            using var image = SKImage.FromBitmap(bitmap);
            canvas.DrawImage(image,
                new SKRect((float)(crop.X * bitmap.Width), (float)(crop.Y * bitmap.Height), (float)((crop.X + crop.Width) * bitmap.Width), (float)((crop.Y + crop.Height) * bitmap.Height)),
                new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        });
        return picture;
    }

    public void Paste(Picture other, int left, int top)
    {
        for (var y = 0; y < other.Height; y++) Array.Copy(other.Pixels, y * other.Width, Pixels, (top + y) * Width + left, other.Width);
    }

    public Picture Cut(Crop crop, int width, int height)
    {
        using var bitmap = ToBitmap();
        return From(bitmap, crop, width, height);
    }

    public byte[] ToSmallGray(int width, int height) => Cut(Crop.Whole, width, height).Pixels
        .Select(c => (byte)(((c >> 16 & 255) * 3 + (c >> 8 & 255) * 6 + (c & 255)) / 10)).ToArray();

    private SKBitmap ToBitmap()
    {
        var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        MemoryMarshal.AsBytes(Pixels.AsSpan()).CopyTo(bitmap.GetPixelSpan());
        return bitmap;
    }

    public static Picture Decode(ReadOnlySpan<byte> file, SKColor behindTransparent)
    {
        using var image = SKBitmap.Decode(file) ?? throw new InvalidDataException("A picture in the file could not be read.");
        using var flat = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(behindTransparent);
            canvas.DrawBitmap(image, 0, 0);
        }
        var picture = new Picture(flat.Width, flat.Height);
        for (var y = 0; y < flat.Height; y++)
            MemoryMarshal.Cast<byte, uint>(flat.GetPixelSpan().Slice(y * flat.RowBytes, flat.Width * 4))
                .CopyTo(picture.Pixels.AsSpan(y * flat.Width));
        return picture;
    }
}
