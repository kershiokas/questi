using System.Globalization;
using Avalonia.Media.Imaging;
using Questi.Core;

namespace Questi.App;

public sealed class BodyPictures
{
    private const int Size = 192;

    private readonly Dictionary<string, (Rig AsInFile, int Turn, double Scale, Bitmap Picture)> _known = [];
    private readonly Renderer _renderer = new();

    public Bitmap Of(Rig body)
    {
        var (asInFile, turn, scale) = (body.AsInFile ?? body, body.Setup.Turn, body.Setup.Scale ?? 1);
        if (_known.TryGetValue(body.Name, out var known) && IsSame(known.AsInFile, asInFile) && known.Turn == turn && known.Scale == scale) return known.Picture;
        var world = body.RestOnItsOwn();
        var picture = new Picture(Size, Size);
        _renderer.Draw(picture, Camera.Fit(body.Outline(world, false).ToList(), Camera.Default.Yaw, Camera.Default.Pitch), body, world, null);
        var bitmap = Bitmaps.From(picture);
        _known[body.Name] = (asInFile, turn, scale, bitmap);
        return bitmap;
    }

    public static string HeightOf(Rig body) => string.Create(CultureInfo.InvariantCulture, $"{BodyFit.HeightOf(body):0.0#} high");

    private static bool IsSame(Rig one, Rig other) => ReferenceEquals(one.Joints, other.Joints) && ReferenceEquals(one.Parts, other.Parts);
}
