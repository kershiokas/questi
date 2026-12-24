using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public static class UnevenMotion
{
    private const double Frame = 1 / Take.FrameRate;
    private const double SpeedChange = 200;
    private const double UsualChangeTimes = 2.5;
    private const double NearWritten = 1.6 * Frame;
    private const int FramesAround = 2;
    private const double Still = 5;
    private const double Busy = 60;
    private const double MostOfIt = 0.7;
    private const double LongFreeze = 0.5;
    private const double ShortestFreeze = 0.2;
    private const double NeverMoved = 1.5;
    private const double ClearlyMoved = 20;
    private const double AtLimit = 0.5;

    public static IEnumerable<Finding> FindMistakes(Take take, JointLimits limits)
    {
        var count = (int)Math.Floor(take.Length / Frame + 1e-6);
        if (count < 2) return [];
        var anatomy = new Anatomy(take.Body);
        var poses = Enumerable.Range(0, count + 1).Select(i => take.Pose(Math.Min(i * Frame, take.Length))).ToList();
        var places = take.Body.Joints.ToDictionary(j => j.Part, j => poses.Select(p => p.GetValueOrDefault(j.Part, Xf.Identity)).ToList());
        var speeds = places.ToDictionary(p => p.Key, p => p.Value.Zip(p.Value.Skip(1), (a, b) => a.TurnTo(b) / (float)Frame).ToList());
        return Jerks(take, limits, anatomy, places, speeds).Concat(Frozen(take, anatomy, places, speeds));
    }

    private static IEnumerable<Finding> Jerks(Take take, JointLimits limits, Anatomy anatomy, Dictionary<string, List<Xf>> places, Dictionary<string, List<Vector3>> speeds)
    {
        if (take.WrittenMoments is not { } written) yield break;
        var found = new List<(string Part, int At, double Change)>();
        foreach (var (part, speed) in speeds)
        {
            var changes = speed.Zip(speed.Skip(1), (a, b) => (double)(b - a).Length()).ToList();
            for (var i = 0; i < changes.Count; i++)
            {
                var around = Enumerable.Range(i - FramesAround, 2 * FramesAround + 1).Where(n => n != i && n >= 0 && n < changes.Count).Select(n => changes[n]).DefaultIfEmpty().Max();
                if (changes[i] < SpeedChange || changes[i] <= UsualChangeTimes * around) continue;
                if (written.GetValueOrDefault(part, []).Any(t => Math.Abs(t - (i + 1) * Frame) <= NearWritten)) continue;
                found.Add((part, i + 1, changes[i]));
            }
        }
        foreach (var same in found.GroupBy(f => (Limb: anatomy.LimbOf(f.Part)[0], f.At)))
        {
            var (part, at, change) = same.MaxBy(f => f.Change);
            var stopped = same.Select(f => f.Part).Prepend(part).FirstOrDefault(p => ReachesItsLimit(take.Body, limits, p, places[p], at));
            yield return new Finding(Level.Look, "jerk", part, (at - 1) * Frame, Math.Min((at + 1) * Frame, take.Length), at * Frame, change,
                Text($"{part} jerks, its speed changes by {change:0} degrees/s in one frame where no pose is written{(stopped is null ? "" : $". {stopped} reaches the end of its normal range there")}"));
        }
    }

    private static bool ReachesItsLimit(Rig body, JointLimits limits, string part, List<Xf> places, int at)
    {
        if (limits.For(body.OwnName(part)) is not { } limit) return false;
        var angles = new BodyAngles(body);
        bool Stopped(int index)
        {
            var (bend, side, twist) = angles.Read(part, places[Math.Clamp(index, 0, places.Count - 1)].Rotation);
            return new[] { (bend, limit.Bend), (side, limit.Side), (twist, limit.Twist) }.Any(a => Math.Min(Math.Abs(a.Item1 - a.Item2.Low), Math.Abs(a.Item1 - a.Item2.High)) <= AtLimit);
        }
        return Stopped(at - FramesAround) != Stopped(at + FramesAround);
    }

    private static IEnumerable<Finding> Frozen(Take take, Anatomy anatomy, Dictionary<string, List<Xf>> places, Dictionary<string, List<Vector3>> speeds)
    {
        var least = Math.Clamp(take.Length / 2, ShortestFreeze, LongFreeze);
        var moved = places.ToDictionary(p => p.Key, p => p.Value.Max(x => Math.Max(x.DegreesTo(p.Value[0]), Vector3.Distance(x.Position, p.Value[0].Position) / Math.Max(1e-6, take.Body.Size) * 100)));
        var limbs = anatomy.Limbs.Select(l => l.Where(speeds.ContainsKey).ToList()).Where(l => l.Count > 0 && (take.Used is not { } used || l.All(used.Contains)) && !take.Planted.Any(p => l.Contains(p.Part))
            && !take.Reaches.Any(r => r.Carries && l.Contains(anatomy.Find(r.Point)!.Part))).ToList();
        var never = moved.Values.Max() < ClearlyMoved ? [] : limbs.Where(l => l.All(p => moved[p] < NeverMoved)).ToList();
        if (never.Count > 0)
            yield return new Finding(Level.Look, "still", never[0][0], 0, take.Length, 0, take.Length,
                Text($"Never moves while the rest does: {string.Join(", ", never.Select(l => l.Count == 1 ? l[0] : $"{l[0]} to {l[^1]}"))}. Even a small movement looks more alive, except for something that is fixed"));
        foreach (var limb in limbs.Except(never))
        {
            var others = speeds.Keys.Except(limb).ToList();
            var count = speeds[limb[0]].Count;
            bool IsFrozen(int i) => limb.All(p => speeds[p][i].Length() < Still && Vector3.Distance(places[p][i].Position, places[p][i + 1].Position) < take.Body.Size * Frame / 100);
            bool OthersMove(int from, int to) => Enumerable.Range(from, to - from + 1).Count(i => others.Any(p => speeds[p][i].Length() > Busy)) >= (to - from + 1) * MostOfIt;
            for (var start = 0; start < count; start++)
            {
                if (!IsFrozen(start)) continue;
                var end = start;
                while (end + 1 < count && IsFrozen(end + 1)) end++;
                if ((end + 1 - start) * Frame >= least && OthersMove(start, end))
                    yield return new Finding(Level.Look, "still", limb[0], start * Frame, (end + 1) * Frame, start * Frame, (end + 1 - start) * Frame,
                        Text($"{(limb.Count == 1 ? limb[0] : $"{limb[0]} to {limb[^1]}")} stands still for {(end + 1 - start) * Frame:0.00} s while the rest moves"));
                start = end;
            }
        }
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
