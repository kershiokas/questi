using System.Numerics;
using System.Runtime.CompilerServices;

namespace Questi.Core;

public sealed class ObjectShape
{
    private const int Directions = 200;
    private const float Touching = 1e-4f;

    private static readonly ConditionalWeakTable<IReadOnlyList<Mesh>, IReadOnlyList<Vector3>> Known = [];

    private readonly List<(Xf Place, Vector3 Size, IReadOnlyList<Mesh>? Meshes, float Scale)> _pieces = [];

    public ObjectShape(RigObject item, Rig body)
    {
        var (sum, weight) = (Vector3.Zero, 0f);
        var outline = new List<Vector3>();
        foreach (var piece in body.Props.Where(p => p.Object == item.Id && p.Meshes is not { Count: 0 }))
        {
            var place = item.Offset.Inverse() * piece.Offset;
            var share = MathF.Max(1e-6f, piece.Size.X * piece.Size.Y * piece.Size.Z);
            sum += place.Position * share;
            weight += share;
            _pieces.Add((place, piece.Size, piece.Meshes, piece.Scale));
            outline.AddRange(piece.Meshes is { } meshes ? Known.GetValue(meshes, OutlineOf).Select(p => place.Apply(p * piece.Scale)) : Enumerable.Range(0, 8).Select(i => place.Apply(Box.Corner(piece.Size, i))));
        }
        (Middle, Outline) = (weight > 0 ? sum / weight : Vector3.Zero, outline);
    }

    public Vector3 Middle { get; }

    public IReadOnlyList<Vector3> Outline { get; }

    public float LowestAt(Xf place) => Outline.Select(p => place.Apply(p).Y).DefaultIfEmpty(float.MaxValue).Min();

    public float ReachAgainst(Vector3 way, Quaternion turned) => Outline.Select(p => Vector3.Dot(Vector3.Transform(Middle - p, turned), way)).DefaultIfEmpty().Max();

    public Xf SideToward(Vector3 way) => OutOf(Vector3.Transform(-Vector3.UnitZ, OutOf(way).Rotation));

    public Xf OutOf(Vector3 way)
    {
        way = way.Length() < Touching ? Vector3.UnitY : Vector3.Normalize(way);
        var (far, normal) = (0f, way);
        foreach (var (place, size, meshes, scale) in _pieces)
        {
            var inside = place.Inverse();
            var (from, along) = (inside.Apply(Middle), inside.Turn(way));
            foreach (var (distance, face) in meshes is null ? BoxHits(from, along, size / 2) : MeshHits(from / scale, along, meshes).Select(h => (h.Distance * scale, h.Face)))
                if (distance > far) (far, normal) = (distance, place.Turn(face));
        }
        var point = far > 0 || Outline.Count == 0 ? Middle + way * far : Outline.MaxBy(p => Vector3.Dot(p, way));
        return new Xf(point, Xf.Between(-Vector3.UnitZ, Vector3.Dot(normal, way) < 0 ? -normal : normal));
    }

    private static IEnumerable<(float Distance, Vector3 Face)> BoxHits(Vector3 from, Vector3 along, Vector3 half)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            if (MathF.Abs(along[axis]) < 1e-6f) continue;
            var distance = (MathF.CopySign(half[axis], along[axis]) - from[axis]) / along[axis];
            var hit = from + along * distance;
            var face = Vector3.Zero;
            face[axis] = MathF.CopySign(1, along[axis]);
            if (Enumerable.Range(0, 3).All(i => i == axis || MathF.Abs(hit[i]) <= half[i] + 1e-4f)) yield return (distance, face);
        }
    }

    private static IEnumerable<(float Distance, Vector3 Face)> MeshHits(Vector3 from, Vector3 along, IReadOnlyList<Mesh> meshes)
    {
        foreach (var mesh in meshes)
            for (var i = 0; i + 2 < mesh.Corners.Length; i += 3)
            {
                var (a, b, c) = (mesh.Points[mesh.Corners[i]], mesh.Points[mesh.Corners[i + 1]], mesh.Points[mesh.Corners[i + 2]]);
                var (first, second) = (b - a, c - a);
                var across = Vector3.Cross(along, second);
                var turned = Vector3.Dot(first, across);
                if (MathF.Abs(turned) < 1e-12f) continue;
                var shift = from - a;
                var u = Vector3.Dot(shift, across) / turned;
                var other = Vector3.Cross(shift, first);
                var v = Vector3.Dot(along, other) / turned;
                if (u < -1e-4f || v < -1e-4f || u + v > 1.0001f) continue;
                yield return (Vector3.Dot(second, other) / turned, Vector3.Normalize(Vector3.Cross(first, second)));
            }
    }

    public float Into(Xf place, Xf part, Vector3 size)
    {
        var deep = _pieces.Select(p => Box.Overlap(place * p.Place, p.Size, part, size)).DefaultIfEmpty().Max();
        if (deep <= 0) return 0;
        var middle = place.Apply(Middle);
        var inside = part.Inverse().Apply(middle);
        var away = middle - part.Apply(Vector3.Clamp(inside, -size / 2, size / 2));
        return away.Length() < Touching ? deep : MathF.Max(0, MathF.Min(deep, ReachAgainst(Vector3.Normalize(away), place.Rotation) - away.Length()));
    }

    private static IReadOnlyList<Vector3> OutlineOf(IReadOnlyList<Mesh> meshes)
    {
        var points = meshes.SelectMany(m => m.Points).Distinct().ToArray();
        return points.Length <= Directions ? points : Enumerable.Range(0, Directions).Select(i =>
        {
            var up = 1 - 2 * (i + 0.5f) / Directions;
            var around = i * MathF.PI * (3 - MathF.Sqrt(5));
            var way = new Vector3(MathF.Cos(around) * MathF.Sqrt(1 - up * up), up, MathF.Sin(around) * MathF.Sqrt(1 - up * up));
            return points.MaxBy(p => Vector3.Dot(p, way));
        }).Distinct().ToList();
    }
}
