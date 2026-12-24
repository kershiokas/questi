using System.Numerics;

namespace Questi.Core;

public static class Balance
{
    private const float Touching = 0.1f;
    private const int CornersOfASole = 4;

    public static double? Beyond(Rig body, IReadOnlyDictionary<string, Xf> world, float floor, IReadOnlyCollection<string> planted, string who = "")
    {
        var ground = body.PartsOf(who).SelectMany(p =>
        {
            var corners = Enumerable.Range(0, 8).Select(i => world[p.Key].Apply(Box.Corner(p.Value, i))).OrderBy(c => c.Y).ToList();
            return planted.Contains(p.Key) ? corners.Take(CornersOfASole) : corners.Where(c => c.Y <= floor + Touching);
        }).Select(c => new Vector2(c.X, c.Z)).ToList();
        if (ground.Count == 0) return null;
        var middle = body.MiddleOfWeight(world, who);
        return Outside(Around(ground), new Vector2(middle.X, middle.Z));
    }

    private static List<Vector2> Around(List<Vector2> points)
    {
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (sorted.Count < 3) return sorted;
        var lower = Half(sorted);
        var upper = Half(Enumerable.Reverse(sorted));
        return [.. lower.SkipLast(1), .. upper.SkipLast(1)];
    }

    private static List<Vector2> Half(IEnumerable<Vector2> points)
    {
        var half = new List<Vector2>();
        foreach (var point in points)
        {
            while (half.Count > 1 && Cross(half[^1] - half[^2], point - half[^2]) <= 0) half.RemoveAt(half.Count - 1);
            half.Add(point);
        }
        return half;
    }

    private static double Outside(List<Vector2> corners, Vector2 point)
    {
        if (corners.Count == 1) return Vector2.Distance(corners[0], point);
        var sides = corners.Select((c, i) => (From: c, To: corners[(i + 1) % corners.Count])).ToList();
        return corners.Count > 2 && sides.All(s => Cross(s.To - s.From, point - s.From) >= 0) ? 0 : sides.Min(s => ToSide(s.From, s.To, point));
    }

    private static double ToSide(Vector2 from, Vector2 to, Vector2 point)
    {
        var along = to - from;
        var share = Math.Clamp(Vector2.Dot(point - from, along) / MathF.Max(1e-9f, along.LengthSquared()), 0, 1);
        return Vector2.Distance(from + along * share, point);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}
