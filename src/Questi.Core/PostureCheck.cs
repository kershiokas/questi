using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public static class PostureCheck
{
    private const double NearTheEnd = 0.8;
    private const double ClearTwist = 60;
    private const double SeenTwist = 0.1;
    private const double LeastLean = 15;
    private const double MostLean = 60;
    private const double LeastAway = 15;
    private const double AlongTheBody = 20;
    private const double LongLean = 0.5;
    private const double MostOfTheLean = 0.6;
    private const float StillHanging = 0.5f;
    private const float MainPart = 0.75f;

    public static IEnumerable<Finding> FindMistakes(Take take)
    {
        var anatomy = new Anatomy(take.Body);
        var times = take.Times(Take.FrameRate);
        return Twisted(take, anatomy, times).Concat(TakenAlong(take, anatomy, times));
    }

    private static IEnumerable<Finding> Twisted(Take take, Anatomy anatomy, IReadOnlyList<double> times)
    {
        var limits = take.Body.Joints.Select(j => j.Part).Where(p => take.Body.NormalRangeOf(p) is { Twist.IsFree: false }).ToDictionary(p => p, p => take.Body.NormalRangeOf(p)!.Twist);
        if (limits.Count < 2) yield break;
        var read = new BodyAngles(take.Body with { HasUprightAngles = false });
        var parents = take.Body.Joints.ToDictionary(j => j.Part, j => j.Parent);
        var poses = times.Select(take.Pose).ToList();
        foreach (var limb in anatomy.Limbs)
        {
            var parts = limb.Where(limits.ContainsKey).ToList();
            if (parts.Count < 2) continue;
            var worst = poses.Select(pose => Worst(parts, parents, limits, parts.ToDictionary(p => p, p => read.Read(p, pose.GetValueOrDefault(p, Xf.Identity).Rotation).Twist))).ToList();
            foreach (var run in MotionCheck.Runs(times, worst.Select(w => w.Total).ToList(), ClearTwist).Where(r => r.To - r.From >= SeenTwist))
            {
                var twists = worst[run.Index].Twists;
                yield return new Finding(Level.Look, "twist", twists[^1].Part, run.From, run.To, run.At, run.Worst,
                    Text($"{string.Join(" and ", twists.Select(t => Text($"{t.Part} ({t.Twist:0} of {t.End:0})")))} are twisted almost as far as they go at the same time, the limb looks wrung. Bring it there with bend and side of the joints above, so that it needs less twist"));
            }
        }
    }

    private static (double Total, List<(string Part, double Twist, double End)> Twists) Worst(List<string> parts, Dictionary<string, string> parents, Dictionary<string, Range> limits, Dictionary<string, double> twists)
    {
        var groups = new Dictionary<string, List<(string Part, double Twist, double End)>>();
        foreach (var part in NearlyDone(parts))
        {
            var (twist, end) = (twists[part], twists[part] < 0 ? limits[part].Low : limits[part].High);
            var group = groups.TryGetValue(parents[part], out var above) && above[^1].Twist > 0 == twist > 0 ? above.ToList() : [];
            groups[part] = [.. group, (part, twist, end)];
        }
        var most = groups.Values.Where(g => g.Count > 1).MaxBy(g => g.Sum(t => Math.Abs(t.Twist)));
        return most is null ? (0, []) : (most.Sum(t => Math.Abs(t.Twist)), most);

        IEnumerable<string> NearlyDone(List<string> all) => all.Where(p => (twists[p] < 0 ? limits[p].Low : limits[p].High) is var end && Math.Abs(end) > 1e-6 && twists[p] / end >= NearTheEnd);
    }

    private static IEnumerable<Finding> TakenAlong(Take take, Anatomy anatomy, IReadOnlyList<double> times)
    {
        if (take.Floor is null) yield break;
        var rest = take.Body.Solve(new Dictionary<string, Xf>());
        var worlds = times.Select(take.Place).ToList();
        var least = Math.Clamp(take.Length / 2, 0.2, LongLean);
        var found = new List<(string Part, MotionCheck.Streak Run, double Away, double Lean, string On)>();
        foreach (var chain in anatomy.Chains.Where(c => !c.OnFloor && anatomy.Trunk.Contains(c.HangsOn) && c.Parts.Count > 1))
        {
            if (take.Used is { } used && !chain.Parts.Any(used.Contains)) continue;
            var (part, along) = MainOf(anatomy, chain);
            var who = take.Body.WhoOf(part);
            Quaternion TurnOf(string of, int i) => Quaternion.Normalize(worlds[i][of].Rotation * Quaternion.Conjugate(rest[of].Rotation));
            var leans = times.Select((t, i) => IsFree(take, anatomy, chain, who, t) && Between(Vector3.Transform(-Vector3.UnitY, TurnOf(chain.HangsOn, i)), -Vector3.UnitY) is var lean and >= LeastLean and <= MostLean ? lean : 0).ToList();
            foreach (var run in MotionCheck.Runs(times, leans, LeastLean).Where(r => r.To - r.From >= least))
            {
                var (points, down) = (Vector3.Zero, Vector3.Zero);
                for (var i = 0; i < times.Count; i++)
                {
                    if (times[i] < run.From || times[i] > run.To) continue;
                    points += Vector3.Transform(along, TurnOf(part, i));
                    down += Vector3.Transform(-Vector3.UnitY, TurnOf(chain.HangsOn, i));
                }
                var side = Vector3.Normalize(down with { Y = 0 });
                var (away, lean) = (Toward(points, side), Toward(down, side));
                if (Vector3.Normalize(points).Y <= -StillHanging && away >= Math.Max(LeastAway, lean * MostOfTheLean) && away <= lean + AlongTheBody) found.Add((part, run, away, lean, chain.HangsOn));
            }
        }
        foreach (var same in found.GroupBy(f => (f.On, f.Run.From, f.Run.To)))
        {
            var worst = same.MaxBy(f => f.Away);
            yield return new Finding(Level.Look, "posture", worst.Part, worst.Run.From, worst.Run.To, worst.Run.At, worst.Away,
                Text($"{worst.On} leans {worst.Lean:0} degrees and takes {string.Join(", ", same.Select(f => f.Part))} along, on average {worst.Away:0} degrees away from hanging down. What hangs loosely points to the floor, so turn it back by about as much as the body leans"));
        }
    }

    private static bool IsFree(Take take, Anatomy anatomy, Chain chain, string who, double time) =>
        !take.Flights.Any(f => f.Who == who && time >= f.From && time <= f.To)
        && !take.Carried.Any(c => (c.Who ?? "") == who && time >= c.From && time <= c.To)
        && !take.Planted.Any(p => chain.Parts.Contains(p.Part) && time >= p.From && time <= p.To)
        && !take.Reaches.Any(r => time >= r.From && time <= r.To && (chain.Parts.Contains(anatomy.Find(r.Point)!.Part) || r.Carries && take.Body.WhoOf(anatomy.Find(r.Point)!.Part) == who));

    private static (string Part, Vector3 Along) MainOf(Anatomy anatomy, Chain chain)
    {
        var ways = chain.Parts.Zip(chain.Parts.Skip(1), (a, b) => (Part: a, Along: anatomy.PivotOf(b) - anatomy.PivotOf(a))).ToList();
        var longest = ways.Max(w => w.Along.Length());
        return ways.First(w => w.Along.Length() >= longest * MainPart);
    }

    private static double Toward(Vector3 way, Vector3 side) => Math.Atan2(Vector3.Dot(way, side), -way.Y) * 180 / Math.PI;

    private static double Between(Vector3 a, Vector3 b) =>
        a.LengthSquared() < 1e-9f || b.LengthSquared() < 1e-9f ? 0 : Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / Math.PI;

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
