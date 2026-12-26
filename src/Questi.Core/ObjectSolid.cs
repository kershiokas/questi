using System.Numerics;
using System.Runtime.CompilerServices;

namespace Questi.Core;

public sealed class ObjectSolid
{
    private const int SurfaceSpots = 500;

    private sealed record Surface(Vector3[] Points, Vector3[] Spots);

    private static readonly ConditionalWeakTable<IReadOnlyList<Mesh>, Surface> Whole = [];
    private static readonly ConditionalWeakTable<IReadOnlyList<Mesh>, Surface> WithoutTip = [];

    private readonly RigObject _item;
    private readonly List<(Xf Place, PartShape Shape, Vector3[]? Spots)> _pieces = [];

    public ObjectSolid(RigObject item, Rig body, bool withTip = true)
    {
        _item = item;
        Xf InItem(Prop piece) => item.IsLoose ? piece.Offset : item.Offset.Inverse() * piece.Offset;
        var props = body.Props.Where(p => p.Object == item.Id).ToList();
        var tip = withTip ? null : props.FirstOrDefault(p => p is { Base: not null, Tip: not null });
        foreach (var piece in props.Where(p => p.Meshes is not { Count: 0 } && (withTip || p.Tip is null)))
        {
            var place = InItem(piece);
            if (piece.Meshes is not { } meshes)
            {
                _pieces.Add((place, PartShape.OfBox(piece.Size), null));
                continue;
            }
            var toTip = tip is null ? Xf.Identity : InItem(tip).Inverse() * place;
            float BeyondHandle(Vector3 point) => Vector3.Dot(toTip.Apply(point * piece.Scale) - tip!.Base!.Value, tip.Tip!.Value - tip.Base.Value);
            var surface = tip is null ? Whole.GetValue(meshes, m => Read(m, _ => 0)) : WithoutTip.GetValue(meshes, m => Read(m, BeyondHandle));
            if (surface.Points.Length < 4) continue;
            var points = surface.Points.Select(p => p * piece.Scale).ToArray();
            var middle = (points.Aggregate(Vector3.Min) + points.Aggregate(Vector3.Max)) / 2;
            _pieces.Add((place * new Xf(middle, Quaternion.Identity), PartShape.OfPoints(points.Select(p => p - middle).ToArray()), surface.Spots.Select(p => p * piece.Scale - middle).ToArray()));
        }
    }

    public Xf PlaceIn(IReadOnlyDictionary<string, Xf> world) => _item.IsLoose ? world[_item.Key] : world[_item.Limb] * _item.Offset;

    public float LowestAt(Xf place) => _pieces.Count == 0 ? float.MaxValue : _pieces.Min(p => p.Shape.LowestAt(place * p.Place));

    public float Into(Xf place, Xf part, PartShape shape, float enough = 0)
    {
        var deepest = 0f;
        foreach (var (inItem, solid, spots) in _pieces)
        {
            var there = place * inItem;
            var deep = PartShape.Overlap(there, solid, part, shape, MathF.Max(enough, deepest));
            if (deep <= MathF.Max(enough, deepest)) continue;
            var toPart = part.Inverse() * there;
            if (spots is null || spots.Any(s => shape.Contains(toPart.Apply(s)))) deepest = deep;
        }
        return deepest;
    }

    private static Surface Read(IReadOnlyList<Mesh> meshes, Func<Vector3, float> beyond)
    {
        var triangles = meshes.SelectMany(m => Enumerable.Range(0, m.Corners.Length / 3).Select(i => (A: m.Points[m.Corners[i * 3]], B: m.Points[m.Corners[i * 3 + 1]], C: m.Points[m.Corners[i * 3 + 2]])))
            .Select(t => (t.A, t.B, t.C, Area: Vector3.Cross(t.B - t.A, t.C - t.A).Length())).Where(t => t.Area > 0).ToList();
        var cut = triangles.SelectMany(t => new[] { (From: t.A, To: t.B), (From: t.B, To: t.C), (From: t.C, To: t.A) }).Select(e => (e.From, e.To, Start: beyond(e.From), End: beyond(e.To)))
            .Where(e => e.Start * e.End < 0).Select(e => Vector3.Lerp(e.From, e.To, e.Start / (e.Start - e.End)));
        var points = PartShape.OutlineOf(meshes.SelectMany(m => m.Points).Where(p => beyond(p) <= 0).Concat(cut).ToList());
        var step = triangles.Sum(t => (double)t.Area) / SurfaceSpots;
        var (spots, passed, next, number) = (new List<Vector3>(), 0.0, step / 2, 0);
        foreach (var (a, b, c, area) in triangles)
        {
            passed += area;
            for (; next <= passed && spots.Count <= SurfaceSpots; next += step, number++)
            {
                var (u, v) = ((number * 0.7548777f + 0.5f) % 1, (number * 0.5698403f + 0.5f) % 1);
                if (u + v > 1) (u, v) = (1 - u, 1 - v);
                spots.Add(a + (b - a) * u + (c - a) * v);
            }
        }
        return new Surface(points, spots.Where(p => beyond(p) <= 0).ToArray());
    }
}
