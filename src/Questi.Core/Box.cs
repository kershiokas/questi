using System.Numerics;

namespace Questi.Core;

public static class Box
{
    public static Vector3 Corner(Vector3 size, int index) => new(
        (index & 1) == 0 ? -size.X / 2 : size.X / 2,
        (index & 2) == 0 ? -size.Y / 2 : size.Y / 2,
        (index & 4) == 0 ? -size.Z / 2 : size.Z / 2);

    public static float Overlap(Xf placeA, Vector3 sizeA, Xf placeB, Vector3 sizeB)
    {
        var between = placeB.Position - placeA.Position;
        if (between.Length() > (sizeA.Length() + sizeB.Length()) / 2) return 0;
        Span<Vector3> a = [placeA.Turn(Vector3.UnitX), placeA.Turn(Vector3.UnitY), placeA.Turn(Vector3.UnitZ)];
        Span<Vector3> b = [placeB.Turn(Vector3.UnitX), placeB.Turn(Vector3.UnitY), placeB.Turn(Vector3.UnitZ)];
        var least = float.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            least = MathF.Min(least, Along(a[i], between, a, sizeA, b, sizeB));
            least = MathF.Min(least, Along(b[i], between, a, sizeA, b, sizeB));
            for (var j = 0; j < 3; j++)
            {
                var axis = Vector3.Cross(a[i], b[j]);
                if (axis.LengthSquared() > 1e-4f)
                    least = MathF.Min(least, Along(Vector3.Normalize(axis), between, a, sizeA, b, sizeB));
            }
            if (least <= 0) return 0;
        }
        return least;
    }

    private static float Along(Vector3 axis, Vector3 between, Span<Vector3> a, Vector3 sizeA, Span<Vector3> b, Vector3 sizeB) =>
        Reach(axis, a, sizeA) + Reach(axis, b, sizeB) - MathF.Abs(Vector3.Dot(axis, between));

    private static float Reach(Vector3 axis, Span<Vector3> sides, Vector3 size) =>
        (MathF.Abs(Vector3.Dot(axis, sides[0])) * size.X
            + MathF.Abs(Vector3.Dot(axis, sides[1])) * size.Y
            + MathF.Abs(Vector3.Dot(axis, sides[2])) * size.Z) / 2;
}
