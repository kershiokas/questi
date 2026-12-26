using System.Numerics;
using System.Runtime.CompilerServices;

namespace Questi.Core;

public sealed class PartShape
{
    private const int OutlineWays = 200;
    private const int FirstWays = 64;
    private const int Refinements = 5;
    private const int WaysAround = 6;
    private const float FirstStep = 0.25f;
    private const float Tiny = 1e-6f;

    private static readonly Vector3[] Around = Spread(FirstWays).ToArray();
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, Vector3>, IReadOnlyDictionary<string, PartShape>> Known = [];

    private readonly Vector3[] _outline;
    private float[]? _ends;

    private PartShape(Vector3 size, Vector3[] outline) => (Size, _outline) = (size, outline);

    private PartShape Named(Func<string, string> name) => new(Size, _outline) { Beside = Beside.Select(name).ToHashSet() };

    public Vector3 Size { get; }

    public IReadOnlySet<string> Beside { get; private init; } = new HashSet<string>();

    public static PartShape OfPoints(Vector3[] around) => new(Vector3.Max(around.Aggregate(Vector3.Max), -around.Aggregate(Vector3.Min)) * 2, around);

    public bool Contains(Vector3 point)
    {
        var half = Size / 2;
        if (MathF.Abs(point.X) > half.X || MathF.Abs(point.Y) > half.Y || MathF.Abs(point.Z) > half.Z) return false;
        _ends ??= Around.Select(way => _outline.Max(p => Vector3.Dot(p, way))).ToArray();
        for (var i = 0; i < Around.Length; i++)
            if (Vector3.Dot(point, Around[i]) > _ends[i]) return false;
        return true;
    }

    public float LowestAt(Xf place) => place.Position.Y - Reach(place, -Vector3.UnitY);

    public static PartShape OfBox(Vector3 size) => new(size, Enumerable.Range(0, 8).Select(i => Box.Corner(size, i)).ToArray());

    public static IReadOnlyDictionary<string, PartShape> Of(Rig body) => Known.GetValue(body.Parts, _ => Read(body));

    public static float Overlap(Xf placeA, PartShape a, Xf placeB, PartShape b, float enough = 0)
    {
        var least = Box.Overlap(placeA, a.Size, placeB, b.Size);
        if (least <= enough) return least;
        var between = placeB.Apply(b.Middle) - placeA.Apply(a.Middle);
        var best = between.LengthSquared() > Tiny ? Vector3.Normalize(between) : Vector3.UnitY;
        if (Try(best)) return Math.Max(0, least);
        foreach (var way in Around)
            if (Try(way)) return Math.Max(0, least);
        var step = FirstStep;
        for (var round = 0; round < Refinements; round++, step /= 2)
        {
            var turn = Xf.Between(Vector3.UnitY, best);
            for (var i = 0; i < WaysAround; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / WaysAround);
                if (Try(Vector3.Normalize(Vector3.Transform(new Vector3(cos * step, 1, sin * step), turn)))) return Math.Max(0, least);
            }
        }
        return least;

        bool Try(Vector3 way)
        {
            var depth = a.Reach(placeA, way) + b.Reach(placeB, -way) - Vector3.Dot(placeB.Position - placeA.Position, way);
            if (depth < least) (least, best) = (depth, way);
            return least <= enough;
        }
    }

    private Vector3 Middle => _outline.Aggregate(Vector3.Zero, (sum, p) => sum + p) / _outline.Length;

    private float Reach(Xf place, Vector3 way)
    {
        var inside = Vector3.Transform(way, Quaternion.Conjugate(place.Rotation));
        var far = float.MinValue;
        foreach (var point in _outline) far = MathF.Max(far, Vector3.Dot(point, inside));
        return far;
    }

    private static Dictionary<string, PartShape> Read(Rig body)
    {
        if (body.Members.Count > 0)
            return body.Members.SelectMany(m => Of(m.Body).Select(p => (Name: m.Prefix + p.Key, Value: p.Value.Named(n => m.Prefix + n)))).ToDictionary(p => p.Name, p => p.Value);
        var surfaces = body.Meshes.ToDictionary(m => m.Key, m => m.Value.SelectMany(x => x.Points).ToList());
        foreach (var skin in body.Skins)
            foreach (var corner in skin.Shape.Corners.Distinct())
            {
                var bone = skin.Pulls[corner].A;
                if (!surfaces.TryGetValue(skin.Bones[bone], out var points)) surfaces[skin.Bones[bone]] = points = [];
                points.Add(skin.Shape.Points[corner] - skin.Middles[bone]);
            }
        var borders = BordersOf(body.Skins);
        return body.Parts.ToDictionary(p => p.Key, p => surfaces.GetValueOrDefault(p.Key) is { Count: > 3 } points
            ? new PartShape(p.Value, OutlineOf(points)) { Beside = borders.GetValueOrDefault(p.Key) ?? [] }
            : OfBox(p.Value));
    }

    private static Dictionary<string, HashSet<string>> BordersOf(IReadOnlyList<Skin> skins)
    {
        var borders = new Dictionary<string, HashSet<string>>();
        foreach (var skin in skins)
            for (var i = 0; i + 2 < skin.Shape.Corners.Length; i += 3)
            {
                var bones = Enumerable.Range(i, 3).Select(c => skin.Pulls[skin.Shape.Corners[c]].A).Distinct().Select(b => skin.Bones[b]).ToList();
                if (bones.Count < 2) continue;
                foreach (var bone in bones)
                {
                    if (!borders.TryGetValue(bone, out var others)) borders[bone] = others = [];
                    others.UnionWith(bones.Where(b => b != bone));
                }
            }
        return borders;
    }

    internal static Vector3[] OutlineOf(List<Vector3> points)
    {
        var different = points.Distinct().ToList();
        return different.Count <= OutlineWays ? different.ToArray() : Spread(OutlineWays).Select(way => different.MaxBy(p => Vector3.Dot(p, way))).Distinct().ToArray();
    }

    private static IEnumerable<Vector3> Spread(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var up = 1 - 2 * (i + 0.5f) / count;
            var (sin, cos) = MathF.SinCos(i * MathF.PI * (3 - MathF.Sqrt(5)));
            var flat = MathF.Sqrt(1 - up * up);
            yield return new Vector3(cos * flat, up, sin * flat);
        }
    }
}
