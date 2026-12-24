using System.Numerics;

namespace Questi.Core;

public readonly record struct Pull4(int A, int B, int C, int D, Vector4 Weights)
{
    public int this[int index] => index switch { 0 => A, 1 => B, 2 => C, _ => D };

    public static Pull4 Strongest(IEnumerable<(int Bone, float Weight)> pulls, int otherwise)
    {
        var used = pulls.Where(p => p.Weight > 0).GroupBy(p => p.Bone).Select(g => (Bone: g.Key, Weight: g.Sum(p => p.Weight)))
            .OrderByDescending(p => p.Weight).ThenBy(p => p.Bone).Take(4).ToList();
        if (used.Count == 0) return new Pull4(otherwise, otherwise, otherwise, otherwise, Vector4.UnitX);
        var weights = new Vector4();
        for (var i = 0; i < used.Count; i++) weights[i] = used[i].Weight;
        int Bone(int index) => used[Math.Min(index, used.Count - 1)].Bone;
        return new Pull4(Bone(0), Bone(1), Bone(2), Bone(3), weights / Vector4.Dot(weights, Vector4.One));
    }
}

public sealed record Skin(Mesh Shape, IReadOnlyList<string> Bones, Vector3[] Middles, Pull4[] Pulls, int[] Owners)
{
    public static Skin Of(Mesh shape, IReadOnlyList<string> bones, Vector3[] middles, Pull4[] pulls)
    {
        var owners = new int[shape.Corners.Length / 3];
        for (var i = 0; i < owners.Length; i++)
        {
            var (a, b, c) = (pulls[shape.Corners[i * 3]], pulls[shape.Corners[i * 3 + 1]], pulls[shape.Corners[i * 3 + 2]]);
            owners[i] = b.A == c.A ? b.A : a.A == b.A || a.A == c.A || a.Weights.X >= MathF.Max(b.Weights.X, c.Weights.X) ? a.A
                : b.Weights.X >= c.Weights.X ? b.A : c.A;
        }
        return new Skin(shape, bones, middles, pulls, owners);
    }

    public bool Bend(IReadOnlyDictionary<string, Xf> world, Vector3[] points, Vector3[] normals)
    {
        var places = new Matrix4x4[Bones.Count];
        for (var i = 0; i < places.Length; i++)
        {
            if (!world.TryGetValue(Bones[i], out var place)) return false;
            places[i] = Matrix4x4.CreateTranslation(-Middles[i]) * Matrix4x4.CreateFromQuaternion(place.Rotation) * Matrix4x4.CreateTranslation(place.Position);
        }
        for (var i = 0; i < points.Length; i++)
        {
            var pull = Pulls[i];
            var place = places[pull.A] * pull.Weights.X;
            for (var k = 1; k < 4 && pull.Weights[k] > 0; k++) place += places[pull[k]] * pull.Weights[k];
            points[i] = Vector3.Transform(Shape.Points[i], place);
            var normal = Vector3.TransformNormal(Shape.Normals[i], place);
            normals[i] = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY;
        }
        return true;
    }

    public Skin Named(Func<string, string> name) => this with { Bones = Bones.Select(name).ToList() };

    public Skin Turned(Quaternion turn, float scale)
    {
        Vector3 Place(Vector3 point) => Vector3.Transform(point, turn) * scale;
        return this with
        {
            Shape = Shape with { Points = Shape.Points.Select(Place).ToArray(), Normals = Shape.Normals.Select(n => Vector3.Transform(n, turn)).ToArray() },
            Middles = Middles.Select(Place).ToArray(),
        };
    }
}
