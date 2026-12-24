using System.Numerics;

namespace Questi.Core;

public sealed record TravelKey(double Time, Vector3 Place);

public sealed record Travel(double Length, IReadOnlyList<TravelKey> Keys)
{
    private const float ClosePlace = 0.005f;
    public const float LeastShareOfBody = 0.1f;

    public Vector3 Distance => Keys[^1].Place;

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
