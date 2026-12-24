using System.Numerics;
using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record PlacedObject(int Id, string Object, string Limb, float[] Place, float[] Turn, double Size = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Called = null)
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

    public PlacedObject Moved(Xf offset, string? limb = null) => At(Id, Object, limb ?? Limb, offset, Size) with { Called = Called };

    public Xf PlaceOf(Xf onObject) => Offset * (onObject with { Position = onObject.Position * Scale });

    public Xf OnObject(Xf onLimb)
    {
        var place = Offset.Inverse() * onLimb;
        return place with { Position = place.Position / Scale };
    }

    private float Scale => (float)Math.Clamp(Size, Smallest, Biggest);

    public IEnumerable<Prop> Pieces(HeldObject model)
    {
        var size = Scale;
        return model.Props.Select(p => p with
        {
            Owner = Limb, Size = p.Size * size, Offset = Offset * new Xf(p.Offset.Position * size, p.Offset.Rotation), Base = p.Base * size, Tip = p.Tip * size,
            Scale = size, Object = Id, PlaceName = $"object on {Limb}",
        });
    }
}

public interface IObjectHolder
{
    PlacedObjects ReadObjects();

    PlacedObjects ChangeObjects(Library library, Func<PlacedObjects, PlacedObjects> change);

    PlacedObjects SwapObject(Library library, int id, string name);

    Rig BodyWith(Library library, PlacedObjects placed);
}

public sealed record PlacedObjects(int NextId, IReadOnlyList<PlacedObject> Objects)
{
    public static PlacedObjects None { get; } = new(1, []);

    public PlacedObjects Add(string name, string limb, Xf offset, double size = 1) =>
        new(NextId + 1, [.. Objects, PlacedObject.At(NextId, name, limb, offset, size)]);

    public PlacedObjects With(IEnumerable<PlacedObject> more)
    {
        var there = Objects.Select(o => (o.Object, o.Limb)).ToList();
        return more.Where(o => !there.Remove((o.Object, o.Limb))).Aggregate(this, (all, o) => all.Add(o.Object, o.Limb, o.Offset, o.Size));
    }

    public PlacedObjects Change(PlacedObject changed) => this with { Objects = Objects.Select(o => o.Id == changed.Id ? changed : o).ToList() };

    public PlacedObjects Swap(int id, string name, Func<string, HeldObject> find)
    {
        var old = Objects.FirstOrDefault(o => o.Id == id) ?? throw new ProjectProblem("The object to swap is not there any more.");
        var offset = old.Offset;
        if (find(old.Object).TipPlace is { } was && find(name).TipPlace is { } now) offset = offset with { Rotation = Quaternion.Normalize(offset.Rotation * Xf.Between(now, was)) };
        return Change(old.Moved(offset) with { Object = name });
    }

    public PlacedObjects Named(Rig body, Func<string, HeldObject> find, PlacedObjects? before = null)
    {
        var known = this with { Objects = Objects.Select(o => o.Called is null && before?.Objects.FirstOrDefault(b => b.Id == o.Id)?.Called is { } called ? o with { Called = called } : o).ToList() };
        return known with { Objects = known.Objects.Zip(known.InRig(body, find), (item, inRig) => item with { Called = inRig.Name }).ToList() };
    }

    public Rig On(Rig body, Func<string, HeldObject> find)
    {
        foreach (var item in Objects)
            if (!body.Parts.ContainsKey(item.Limb)) throw new ProjectProblem($"{item.Object} belongs to {item.Limb}, which the body does not have.");
        return body with
        {
            Props = [.. body.Props, .. Objects.SelectMany(o => o.Pieces(find(o.Object)))],
            ObjectPoints = PointsOn(body, find),
            Objects = InRig(body, find),
        };
    }

    public PlacedObjects Remove(int id) => this with { Objects = Objects.Where(o => o.Id != id).ToList() };

    public IReadOnlyList<BodyPoint> PointsOn(Rig body, Func<string, HeldObject> find)
    {
        var all = Objects.SelectMany(o => find(o.Object).Setup.Points.Select(p => new BodyPoint(p.Name, o.Limb, o.PlaceOf(p.Offset)) { Object = o.Id, Grips = p.Grip })).ToList();
        var used = new Anatomy(body).Points.Select(p => p.Name).Concat(body.Joints.Select(j => j.Part)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unclear = all.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1 || used.Contains(g.Key)).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Select(point =>
        {
            var wanted = unclear.Contains(point.Name) ? $"{point.Name} on {point.Part}" : point.Name;
            var name = wanted;
            for (var number = 2; !used.Add(name); number++) name = $"{wanted} {number}";
            return point with { Name = name };
        }).ToList();
    }

    public IReadOnlyList<RigObject> InRig(Rig body, Func<string, HeldObject> find)
    {
        var used = new Anatomy(body).Points.Select(p => p.Name).Concat(body.Joints.Select(j => j.Part)).Concat(PointsOn(body, find).Select(p => p.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var several = Objects.GroupBy(o => o.Object, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1 || used.Contains(g.Key)).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        used.UnionWith(Objects.Select(o => o.Called).OfType<string>());
        return Objects.Select(item =>
        {
            var wanted = item.Called ?? (several.Contains(item.Object) ? item.InWords : item.Object);
            var name = wanted;
            if (item.Called is null)
                for (var number = 2; !used.Add(name); number++) name = $"{wanted} {number}";
            var pieces = item.Pieces(find(item.Object)).Select(p => (Piece: p, Place: item.Offset.Inverse() * p.Offset)).ToList();
            Vector3? tip = pieces.FirstOrDefault(p => p.Piece.Tip is not null) is { Piece: { } blade } found ? found.Place.Apply(blade.Tip!.Value) : null;
            return new RigObject(item.Id, name, item.Limb, item.Offset, tip, pieces.Count == 0 ? Vector3.Zero : pieces.Select(p => p.Piece.Size).Aggregate(Vector3.Max))
            {
                Model = item.Object, Grips = find(item.Object).Setup.Points.Where(p => p.Grip).Select(p => item.Offset.Inverse() * item.PlaceOf(p.Offset)).ToList(),
            };
        }).ToList();
    }

    [JsonIgnore]
    public string InWords => Objects.Count == 0 ? "no objects" : string.Join(", ", Objects.Select(o => o.InWords));
}
