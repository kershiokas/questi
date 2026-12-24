using Avalonia.Media.Imaging;
using Questi.Core;

namespace Questi.App;

public sealed class ObjectPictures
{
    private const int Size = 128;
    private const string Holder = "root";

    private readonly Dictionary<HeldObject, Bitmap> _known = new(ReferenceEqualityComparer.Instance);
    private readonly Renderer _renderer = new();

    public Bitmap Of(HeldObject model)
    {
        if (_known.TryGetValue(model, out var known)) return known;
        var rig = new Rig
        {
            Name = model.Name, Root = Holder, Joints = [], Parts = new Dictionary<string, System.Numerics.Vector3>(),
            Props = PlacedObject.At(1, model.Name, Holder, Xf.Identity).Pieces(model).ToList(),
        };
        var world = new Dictionary<string, Xf> { [Holder] = Xf.Identity };
        var picture = new Picture(Size, Size);
        _renderer.Draw(picture, Camera.Fit(rig.Outline(world, true).ToList(), 125, 25), rig, world, null);
        return _known[model] = Bitmaps.From(picture);
    }

    public void Keep(IEnumerable<HeldObject> models)
    {
        foreach (var old in _known.Keys.Except(models, ReferenceEqualityComparer.Instance).Cast<HeldObject>().ToList()) _known.Remove(old);
    }
}
