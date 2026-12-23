using System.Numerics;
using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record PlacedObject(int Id, string Object, string Limb, float[] Place, float[] Turn, double Size = 1)
{
    public const double Smallest = 0.2;
    public const double Biggest = 4;

    [JsonIgnore]
    public Xf Offset => Place is [var x, var y, var z] && Turn is [var a, var b, var c, var d] && new Quaternion(a, b, c, d) is var turn && turn.LengthSquared() > 1e-6f
        ? new Xf(new Vector3(x, y, z), Quaternion.Normalize(turn))
        : throw new ProjectProblem($"The place of {Object} on {Limb} cannot be read.");

    [JsonIgnore]
    public string InWords => $"{Object} on {Limb}";

    public static PlacedObject At(int id, string name, string limb, Xf offset, double size = 1)
    {
        static float Short(float number) => MathF.Round(number, 5);
        var (p, r) = (offset.Position, offset.Rotation);
        return new PlacedObject(id, name, limb, [Short(p.X), Short(p.Y), Short(p.Z)], [Short(r.X), Short(r.Y), Short(r.Z), Short(r.W)], size);
    }

    public PlacedObject Moved(Xf offset) => At(Id, Object, Limb, offset, Size);

    public IEnumerable<Prop> Pieces(HeldObject model)
    {
        var size = (float)Math.Clamp(Size, Smallest, Biggest);
        return model.Props.Select(p => p with
        {
            Owner = Limb, Size = p.Size * size, Offset = Offset * new Xf(p.Offset.Position * size, p.Offset.Rotation), Base = p.Base * size, Tip = p.Tip * size,
        });
    }
}

public sealed record PlacedObjects(int NextId, IReadOnlyList<PlacedObject> Objects)
{
    public static PlacedObjects None { get; } = new(1, []);

    public PlacedObjects Add(string name, string limb, Xf offset, double size = 1) =>
        new(NextId + 1, [.. Objects, PlacedObject.At(NextId, name, limb, offset, size)]);

    public PlacedObjects Change(PlacedObject changed) => this with { Objects = Objects.Select(o => o.Id == changed.Id ? changed : o).ToList() };

    public PlacedObjects Remove(int id) => this with { Objects = Objects.Where(o => o.Id != id).ToList() };

    [JsonIgnore]
    public string InWords => Objects.Count == 0 ? "no objects" : string.Join(", ", Objects.Select(o => o.InWords));
}
