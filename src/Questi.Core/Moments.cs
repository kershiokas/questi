namespace Questi.Core;

public static class Moments
{
    public static IReadOnlyList<double> Even(double from, double to, int count) =>
        Tidy(Enumerable.Range(0, count).Select(i => count == 1 ? (from + to) / 2 : from + (to - from) * i / (count - 1)), from, to);

    public static IReadOnlyList<double> WhereItMoves(Take take, double from, double to, int count)
    {
        if (count < 3) return Even(from, to, count);
        var times = take.Times(240).Where(t => t > from && t < to).Prepend(from).Append(to).ToList();
        var worlds = times.Select(take.Place).ToList();
        var moved = new double[times.Count];
        for (var i = 1; i < times.Count; i++)
            moved[i] = moved[i - 1] + take.Body.Parts.Keys.Sum(p => (worlds[i][p].Position - worlds[i - 1][p].Position).Length());
        return moved[^1] < 1e-3 ? Even(from, to, count) : Tidy(Spread(times, moved, count), from, to);
    }

    public static IReadOnlyList<double> Spread(IReadOnlyList<double> times, double[] moved, int count)
    {
        var (from, to, total) = (times[0], times[^1], moved[^1]);
        if (count < 2 || to <= from) return [from];
        var progress = times.Select((t, i) => total < 1e-3 ? (t - from) / (to - from) : 0.6 * moved[i] / total + 0.4 * (t - from) / (to - from)).ToArray();
        var picked = new List<double>();
        for (var n = 0; n < count; n++)
        {
            var i = Array.FindIndex(progress, p => p >= (double)n / (count - 1) - 1e-9);
            picked.Add(i < 0 ? to : times[i]);
        }
        return picked;
    }

    private static List<double> Tidy(IEnumerable<double> times, double from, double to)
    {
        const double frame = 1 / Take.FrameRate;
        return times.Select(t => t - from < frame / 2 ? from : to - t < frame / 2 ? to : Math.Round(t / frame) * frame)
            .Where(t => t == from || t == to || t - from > frame / 2 && to - t > frame / 2)
            .Distinct().Order().ToList();
    }
}
