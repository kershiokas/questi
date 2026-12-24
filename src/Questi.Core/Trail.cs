using System.Numerics;

namespace Questi.Core;

public sealed record TrailDot(double Time, Vector3 Place);

public sealed record Trail(string Name, string ColorName, Vector3 Color, IReadOnlyList<TrailDot> Dots, int FramesPerDot)
{
    public const int Most = 4;

    private const int UsualCount = 2;
    private const int MostDots = 180;
    private const float LeastShareOfBody = 0.02f;

    private static readonly (string Name, Vector3 Color)[] Colors =
        [("yellow", new(255, 214, 60)), ("blue", new(90, 200, 255)), ("green", new(130, 235, 110)), ("violet", new(205, 150, 255))];

    public double Way => Dots.Zip(Dots.Skip(1), (a, b) => (double)Vector3.Distance(a.Place, b.Place)).Sum();

    public (double Speed, double At) Fastest => Dots.Zip(Dots.Skip(1), (a, b) => (Speed: Vector3.Distance(a.Place, b.Place) / Math.Max(1e-6, b.Time - a.Time), At: (a.Time + b.Time) / 2))
        .DefaultIfEmpty().MaxBy(s => s.Speed);

    public static IReadOnlyList<Trail> Of(Take take, double from, double to, IReadOnlyList<string> names)
    {
        var anatomy = new Anatomy(take.Body);
        var points = names.Select(n => Find(take.Body, anatomy, n) ?? throw new ProjectProblem($"There is no point \"{n}\" to follow. There is: {string.Join(", ", KnownNames(take.Body, anatomy))}.")).ToList();
        return Follow(take, from, to, points);
    }

    public static IReadOnlyList<Trail> OfFurthest(Take take, double from, double to)
    {
        var anatomy = new Anatomy(take.Body);
        var points = ObjectEnds(take.Body).Concat(anatomy.Ends.Select(e => anatomy.Find(e)!)).ToList();
        var least = take.Body.Size * LeastShareOfBody;
        var chosen = points.Zip(Follow(take, from, to, points), (point, trail) => (Point: point, trail.Way)).Where(p => p.Way >= least)
            .OrderByDescending(p => Math.Round(p.Way, 3)).DistinctBy(p => anatomy.LimbOf(p.Point.Part)[0]).Take(UsualCount).Select(p => p.Point).ToList();
        return Follow(take, from, to, chosen);
    }

    private static List<Trail> Follow(Take take, double from, double to, IReadOnlyList<BodyPoint> points)
    {
        var frames = (int)Math.Floor((to - from) * Take.FrameRate + 1e-6);
        var step = Math.Max(1, (int)Math.Ceiling(frames / (double)MostDots));
        var worlds = Enumerable.Range(0, frames / step + 1).Select(i => from + i * step / Take.FrameRate).Where(t => t < to - 1e-6).Append(to).Select(t => (Time: t, World: take.Place(t))).ToList();
        return points.Select((p, i) => new Trail(p.Name, Colors[i % Colors.Length].Name, Colors[i % Colors.Length].Color,
            worlds.Select(w => new TrailDot(w.Time, w.World[p.Part].Apply(p.Offset.Position))).ToList(), step)).ToList();
    }

    private static BodyPoint? Find(Rig body, Anatomy anatomy, string name) =>
        anatomy.Find(name) ?? KnownPoints(body, anatomy).FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<BodyPoint> KnownPoints(Rig body, Anatomy anatomy) =>
        anatomy.Points.Concat(body.ObjectPoints).Concat(ObjectEnds(body)).Concat(body.Joints.Select(j => anatomy.Find(j.Part)!));

    private static IEnumerable<string> KnownNames(Rig body, Anatomy anatomy) => KnownPoints(body, anatomy).Select(p => p.Name).Distinct();

    private static IEnumerable<BodyPoint> ObjectEnds(Rig body) => body.Props.GroupBy(p => p.PlaceName).Select(pieces =>
    {
        var piece = pieces.FirstOrDefault(p => p.Tip is not null) ?? pieces.MaxBy(p => p.Size.X * p.Size.Y * p.Size.Z)!;
        return new BodyPoint(pieces.Key, piece.Owner, piece.Offset * new Xf(piece.Tip ?? Vector3.Zero, Quaternion.Identity));
    });
}
