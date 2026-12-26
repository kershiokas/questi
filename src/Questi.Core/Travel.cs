using System.Numerics;

namespace Questi.Core;

public sealed record TravelKey(double Time, Vector3 Place);

public sealed record Travel(double Length, IReadOnlyList<TravelKey> Keys)
{
    private const float ClosePlace = 0.005f;
    public const float LeastShareOfBody = 0.1f;

    public bool Loops { get; init; }

    public Vector3 Distance => Keys[^1].Place;

    public double Speed => Distance.Length() / Length;

    public string InWords => FormattableString.Invariant($"{Distance.Length():0.##} every round, {Speed:0.##} per second");

    public static Travel? OfRound(Take take, string who = "") => PerRound(take, who) is var distance && distance != Vector3.Zero ? Steady(take.Length, distance) : null;

    public static Vector3 PerRound(Take take, string who = "")
    {
        if (!take.Loops || take.Body.Everyone.FirstOrDefault(m => m.Name == who) is not { } member || take.Body.Parts.ContainsKey(member.Root)) return Vector3.Zero;
        var (first, last) = (take.Place(0), take.Place(take.Length));
        var way = take.Body.Joints.Where(j => j.Parent == member.Root).Select(j => (last[j.Part].Position - first[j.Part].Position) with { Y = 0 }).MaxBy(w => w.Length());
        return way.Length() >= (take.Travels ? 1e-3f : take.Body.Size * LeastShareOfBody) ? way : Vector3.Zero;
    }

    public static Take Still(Take take)
    {
        var ways = take.Body.Everyone.Select(m => (m.Name, Way: PerRound(take, m.Name))).Where(w => w.Way != Vector3.Zero).ToList();
        return ways.Count == 0 ? take : take with
        {
            Travels = false,
            Pose = time => ways.Aggregate(take.Pose(time), (pose, w) => take.Body.Shifted(pose, w.Way * (float)(-time / take.Length), w.Name)),
        };
    }

    private static Travel Steady(double length, Vector3 distance) => new(length, [new TravelKey(0, Vector3.Zero), new TravelKey(length, distance)]) { Loops = true };

    public Vector3 At(double time)
    {
        var next = 0;
        while (next < Keys.Count && Keys[next].Time < time) next++;
        if (next == 0) return Keys[0].Place;
        if (next == Keys.Count) return Keys[^1].Place;
        var (from, to) = (Keys[next - 1], Keys[next]);
        return Vector3.Lerp(from.Place, to.Place, (float)((time - from.Time) / (to.Time - from.Time)));
    }

    public static (Travel Travel, Take InPlace)? Of(Take take)
    {
        var body = take.Body;
        if (body.Parts.ContainsKey(body.Root)) return null;
        if (OfRound(take) is { } steady) return (steady, Still(take));
        var start = Middle(0);
        Vector3 Middle(double time) => body.MiddleOfWeight(take.Place(time)) with { Y = 0 };
        var places = take.Times(Take.FrameRate).Select(t => new TravelKey(Math.Round(t, 5), Middle(t) - start)).ToList();
        if (places.Max(p => p.Place.Length()) < body.Size * LeastShareOfBody) return null;
        return (new Travel(take.Length, Thinned(places)), take with { Pose = time => body.Shifted(take.Pose(time), start - Middle(time)) });
    }

    private static List<TravelKey> Thinned(List<TravelKey> all)
    {
        var used = new SortedSet<int> { 0, all.Count - 1 };
        Split(0, all.Count - 1);
        return used.Select(i => all[i]).ToList();

        void Split(int from, int to)
        {
            var (worst, at) = (ClosePlace, -1);
            for (var i = from + 1; i < to; i++)
            {
                var share = (float)((all[i].Time - all[from].Time) / (all[to].Time - all[from].Time));
                var off = Vector3.Distance(Vector3.Lerp(all[from].Place, all[to].Place, share), all[i].Place);
                if (off > worst) (worst, at) = (off, i);
            }
            if (at < 0) return;
            used.Add(at);
            Split(from, at);
            Split(at, to);
        }
    }
}
