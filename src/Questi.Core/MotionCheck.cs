using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public sealed record BiggestTurn(string Part, double Time, double Degrees);

public enum Level
{
    Problem,
    Look,
}

public sealed record Finding(Level Level, string Kind, string Part, double From, double To, double WorstAt, double Amount, string Text);

public sealed class MotionCheck(Take take, JointLimits limits, IReadOnlyList<(GoodPart Good, Take Then)>? good = null)
{
    private const double ChangedTurn = 4;
    private const double ChangedPlace = 0.08;
    private const double CrossingRate = 240;
    private const double BrokenTurn = 90;
    private const double FastTurn = 60;
    private const double JumpTurn = 25;
    private const double JumpTimes = 2.5;
    private const double FarBeyondLimit = 30;
    private const double SmallCrossing = 0.2;
    private const double DeepCrossing = 0.45;
    private const double BladeCrossing = 0.05;
    private const double TouchingFloor = 0.1;
    private const double IntoFloor = 0.12;
    private const double Slide = 0.15;
    private const float SameHeight = 0.02f;
    private const double SmallMiss = 0.05;
    private const double BigMiss = 0.2;

    private readonly Skeleton _skeleton = new(take.Body);

    public static BiggestTurn FindBiggestTurn(Take take)
    {
        var biggest = new BiggestTurn("", 0, 0);
        foreach (var (part, turns) in TurnsPerFrame(take))
            foreach (var (time, degrees) in turns)
                if (degrees > biggest.Degrees) biggest = new BiggestTurn(part, time, degrees);
        return biggest;
    }

    public IReadOnlyList<Finding> Run() =>
        Turns().Concat(Bends()).Concat(BodyCrossings()).Concat(BladeCrossings()).Concat(Floor()).Concat(Reaches()).Concat(GoodPartsChanged())
            .OrderBy(f => f.Level).ThenBy(f => f.From).ThenBy(f => f.Part).ToList();

    private static Dictionary<string, List<(double Time, double Degrees)>> TurnsPerFrame(Take take)
    {
        var turns = take.Body.Joints.ToDictionary(j => j.Part, _ => new List<(double, double)>());
        var times = take.Times(Take.FrameRate);
        var before = take.Pose(times[0]);
        foreach (var time in times.Skip(1))
        {
            var now = take.Pose(time);
            foreach (var (part, list) in turns)
                list.Add((time, before.GetValueOrDefault(part, Xf.Identity).DegreesTo(now.GetValueOrDefault(part, Xf.Identity))));
            before = now;
        }
        return turns;
    }

    private IEnumerable<Finding> Turns()
    {
        foreach (var (part, turns) in TurnsPerFrame(take))
            for (var i = 0; i < turns.Count; i++)
            {
                var (time, degrees) = turns[i];
                var from = Math.Max(0, time - 1 / Take.FrameRate);
                var around = Math.Max(i > 0 ? turns[i - 1].Degrees : 0, i + 1 < turns.Count ? turns[i + 1].Degrees : 0);
                if (degrees >= BrokenTurn)
                    yield return new Finding(Level.Problem, "snap", part, from, time, time, degrees,
                        Text($"{part} turns {degrees:0} degrees in one frame"));
                else if (degrees >= JumpTurn && degrees > around * JumpTimes)
                    yield return new Finding(degrees >= FastTurn ? Level.Problem : Level.Look, "snap", part, from, time, time, degrees,
                        Text($"{part} jumps {degrees:0} degrees in one frame, the frames around it move {around:0} at most"));
                else if (degrees >= FastTurn)
                    yield return new Finding(Level.Look, "fast", part, from, time, time, degrees,
                        Text($"{part} turns {degrees:0} degrees in one frame, fast but in line with the frames around it"));
            }
    }

    private IEnumerable<Finding> Bends()
    {
        var times = take.Times(Take.FrameRate);
        var poses = times.Select(take.Pose).ToList();
        var read = new BodyAngles(take.Body);
        foreach (var part in take.Body.Joints.Select(j => j.Part))
        {
            if (limits.For(part) is not { } limit) continue;
            var angles = poses.Select(p => read.Read(part, p.GetValueOrDefault(part, Xf.Identity).Rotation)).ToList();
            foreach (var (name, range, values) in new[]
            {
                ("bend", limit.Bend, angles.Select(a => a.Bend).ToList()),
                ("side", limit.Side, angles.Select(a => a.Side).ToList()),
                ("twist", limit.Twist, angles.Select(a => a.Twist).ToList()),
            })
                foreach (var run in Runs(times, values.Select(range.Beyond).ToList(), 1))
                    yield return new Finding(
                        run.Worst >= FarBeyondLimit ? Level.Problem : Level.Look, "bend", part, run.From, run.To, run.At, run.Worst,
                        Text($"{part} {name} reaches {values[run.Index]:0} degrees, normal is {range.Low:0} to {range.High:0}"));
        }
    }

    private IEnumerable<Finding> BodyCrossings()
    {
        var parts = take.Body.Parts.Keys.ToList();
        var pairs = parts.SelectMany((a, i) => parts.Skip(i + 1).Select(b => (A: a, B: b)))
            .Where(p => !_skeleton.AreJoined(p.A, p.B) && _skeleton.LimbOf(p.A) != _skeleton.LimbOf(p.B)).ToList();
        var times = take.Times(CrossingRate);
        var worlds = times.Select(take.Place).ToList();
        var rest = take.Body.Solve(new Dictionary<string, Xf>());
        foreach (var (a, b) in pairs)
        {
            var normal = Overlap(rest, a, b);
            var (inner, outer) = _skeleton.Trunk.Contains(a) ? (a, b) : (b, a);
            var least = _skeleton.ShareAJoint(a, b) ? DeepCrossing : SmallCrossing;
            foreach (var run in Runs(times, worlds.Select(w => (double)Overlap(w, a, b) - normal).ToList(), least))
                yield return new Finding(
                    run.Worst >= DeepCrossing * 1.5 ? Level.Problem : Level.Look, "through", outer, run.From, run.To, run.At, run.Worst,
                    Text($"{outer} goes {run.Worst:0.00} into {inner}"));
        }
    }

    private float Overlap(Dictionary<string, Xf> world, string a, string b) =>
        Box.Overlap(world[a], take.Body.Parts[a], world[b], take.Body.Parts[b]);

    private IEnumerable<Finding> BladeCrossings()
    {
        var times = take.Times(CrossingRate);
        var worlds = times.Select(take.Place).ToList();
        foreach (var blade in take.Body.Blades)
            foreach (var (part, size) in take.Body.Parts)
            {
                if (part == blade.Owner || part == _skeleton.ParentOf(blade.Owner)) continue;
                var depths = worlds.Select(w => (double)Box.Overlap(w[blade.Owner] * blade.Offset, blade.Size, w[part], size)).ToList();
                foreach (var run in Runs(times, depths, BladeCrossing))
                    yield return new Finding(Level.Problem, "through", blade.Owner, run.From, run.To, run.At, run.Worst,
                        Text($"The blade in {blade.Owner} goes {run.Worst:0.00} into {part}"));
            }
    }

    private IEnumerable<Finding> Floor()
    {
        if (take.Floor is not { } floor) yield break;
        var times = take.Times(Take.FrameRate);
        var worlds = times.Select(take.Place).ToList();
        foreach (var blade in take.Body.Blades)
        {
            var depths = worlds.Select(w => (double)floor - Lowest(w[blade.Owner] * blade.Offset, blade.Size)).ToList();
            foreach (var run in Runs(times, depths, IntoFloor))
                yield return new Finding(Level.Look, "floor", blade.Owner, run.From, run.To, run.At, run.Worst,
                    Text($"The blade in {blade.Owner} goes {run.Worst:0.00} into the floor"));
        }
        foreach (var part in _skeleton.Ends.Where(p => take.Body.Parts.ContainsKey(p)))
        {
            var heights = worlds.Select(w => Lowest(w[part], take.Body.Parts[part]) - (double)floor).ToList();
            foreach (var run in Runs(times, heights.Select(h => -h).ToList(), IntoFloor))
                yield return new Finding(Level.Look, "floor", part, run.From, run.To, run.At, run.Worst,
                    Text($"{part} goes {run.Worst:0.00} into the floor"));
            foreach (var finding in Slides(part, take.Body.Parts[part], times, worlds, heights)) yield return finding;
        }
    }

    private IEnumerable<Finding> Reaches()
    {
        foreach (var stand in take.Planted)
        {
            var times = take.Times(Take.FrameRate).Where(t => t >= stand.From && t <= stand.To).ToList();
            foreach (var run in Runs(times, times.Select(t => take.Missing(stand.Part, t)).ToList(), SmallMiss))
                yield return new Finding(run.Worst >= BigMiss ? Level.Problem : Level.Look, "reach", stand.Part, run.From, run.To, run.At, run.Worst,
                    Text($"{stand.Part} is planted, but the leg is {run.Worst:0.00} too short or too folded to stay there. Move the hips, or plant it for a shorter time"));
        }
    }

    private static IEnumerable<Finding> Slides(string part, Vector3 size, IReadOnlyList<double> times, List<Dictionary<string, Xf>> worlds, List<double> heights)
    {
        for (var start = 0; start < times.Count; start++)
        {
            if (heights[start] > TouchingFloor) continue;
            var end = start;
            while (end + 1 < times.Count && heights[end + 1] <= TouchingFloor) end++;
            var (far, farAt, path, slipped) = (0.0, start, 0.0, Vector3.Zero);
            for (var i = start + 1; i <= end; i++)
            {
                var slip = Slip(worlds[i - 1][part], worlds[i][part], size);
                path += Flat(slip);
                slipped += slip;
                if (Flat(slipped) > far) (far, farAt) = (Flat(slipped), i);
            }
            if (far >= Slide)
                yield return new Finding(Level.Look, "slide", part, times[start], times[end], times[farAt], far,
                    Text($"{part} slides {far:0.00} away while on the floor, {path:0.00} in total"));
            start = end;
        }
    }

    private static Vector3 Slip(Xf before, Xf after, Vector3 size)
    {
        var corners = Enumerable.Range(0, 8).Select(i => Box.Corner(size, i))
            .Select(c => (Height: (before.Apply(c).Y + after.Apply(c).Y) / 2, Moved: after.Apply(c) - before.Apply(c))).ToList();
        var lowest = corners.Min(c => c.Height);
        var touching = corners.Where(c => c.Height < lowest + SameHeight).ToList();
        return touching.Aggregate(Vector3.Zero, (sum, c) => sum + c.Moved) / touching.Count;
    }

    private IEnumerable<Finding> GoodPartsChanged()
    {
        foreach (var (mark, then) in good ?? [])
        {
            var (from, to) = (mark.Target.From ?? 0, mark.Target.To ?? then.Length);
            var times = then.Times(Take.FrameRate).Where(t => t > from && t < to).Prepend(from).Append(to).Distinct().ToList();
            var part = mark.Target.Part is { } named ? take.Body.Props.FirstOrDefault(p => p.PlaceName == named)?.Owner ?? named : null;
            var worst = (Part: "", Time: from, Degrees: 0.0, Distance: 0.0);
            foreach (var time in times)
            {
                var (now, was) = (take.Pose(Math.Min(time, take.Length)), then.Pose(time));
                foreach (var name in part is null ? take.Body.Joints.Select(j => j.Part) : [part])
                {
                    var (a, b) = (now.GetValueOrDefault(name, Xf.Identity), was.GetValueOrDefault(name, Xf.Identity));
                    var (degrees, distance) = (a.DegreesTo(b), (a.Position - b.Position).Length());
                    if (degrees / ChangedTurn + distance / ChangedPlace > worst.Degrees / ChangedTurn + worst.Distance / ChangedPlace)
                        worst = (name, time, degrees, distance);
                }
            }
            if (worst.Degrees < ChangedTurn && worst.Distance < ChangedPlace) continue;
            yield return new Finding(Level.Problem, "good", worst.Part, from, to, worst.Time, worst.Degrees,
                Text($"The user marked this as good ({mark.Target.InWords}), but {worst.Part} is now {worst.Degrees:0} degrees and {worst.Distance:0.00} away from it"));
        }
    }

    private static double Flat(Vector3 move) => new Vector2(move.X, move.Z).Length();

    private static float Lowest(Xf place, Vector3 size) =>
        Enumerable.Range(0, 8).Min(i => place.Apply(Box.Corner(size, i)).Y);

    private readonly record struct Streak(double From, double To, double At, int Index, double Worst);

    private static IEnumerable<Streak> Runs(IReadOnlyList<double> times, List<double> values, double limit)
    {
        for (var start = 0; start < times.Count; start++)
        {
            if (values[start] < limit) continue;
            var (end, worst) = (start, start);
            while (end + 1 < times.Count && values[end + 1] >= limit)
                if (values[++end] > values[worst]) worst = end;
            yield return new Streak(times[start], times[end], times[worst], worst, values[worst]);
            start = end;
        }
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
