using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public enum Level
{
    Problem,
    Look,
}

public sealed record Finding(Level Level, string Kind, string Part, double From, double To, double WorstAt, double Amount, string Text);

public sealed class MotionCheck(Take take, IReadOnlyList<(GoodPart Good, Take Then)>? good = null)
{
    private const double ChangedTurn = 4;
    private const double ChangedPlace = 0.08;
    private const double CrossingRate = 240;
    private const double BrokenTurn = 90;
    private const double FastTurn = 60;
    private const double JumpTurn = 25;
    private const double JumpTimes = 2.5;
    private const double FarBeyondLimit = 30;
    private const double SmallCrossing = 0.0303;
    private const double DeepCrossing = 0.0683;
    private const double BladeCrossing = 0.0076;
    private const double Rounding = 1e-4;
    private const double ShortGap = 0.1;
    private const double TouchingFloor = 0.0152;
    private const double IntoFloor = 0.0182;
    private const double Slide = 0.0228;
    private const float SameHeight = 0.003f;
    private const double FastFoot = 0.5;
    private const double LongSkim = 0.04;
    private const double FarSkim = 0.08;
    private const double SeenSkim = 0.05;
    private const double SmallMiss = 0.0076;
    private const double BigMiss = 0.0303;
    public const double SmallTurnMiss = 3;
    private const double BigTurnMiss = 15;
    private const double HelpTurnMiss = 30;
    private const double OffBalance = 0.0228;
    private const double JustAbove = 0.05;
    private const double LongOffBalance = 0.3;
    private const double LeastPush = 0.1;
    private const double SmallPull = 0.05;
    private const double BigPull = 0.2;

    private readonly Skeleton _skeleton = new(take.Body);
    private readonly Anatomy _anatomy = new(take.Body);
    private readonly IReadOnlyDictionary<string, PartShape> _shapes = PartShape.Of(take.Body);
    private readonly Dictionary<string, double> _sizes = take.Body.Everyone.ToDictionary(m => m.Name, m => Math.Max(1e-6, (double)m.Body.Size));

    public static double SmallMissOn(Rig body) => body.Size * SmallMiss;

    private IReadOnlyList<(string Who, Finding Found)>? _hovering;

    private double SizeAt(string part) => _sizes[take.Body.WhoOf(part)];

    public IReadOnlyList<Finding> Run() =>
        Turns().Concat(Bends()).Concat(BodyCrossings()).Concat(BladeCrossings()).Concat(Floor()).Concat(Hovering.Select(h => h.Found)).Concat(Reaches()).Concat(TurnsMissed()).Concat(Pushes()).Concat(Pulls()).Concat(Unbalanced()).Concat(LoopSeam.FindMistakes(take)).Concat(UnevenMotion.FindMistakes(take)).Concat(PostureCheck.FindMistakes(take)).Concat(ObjectCheck.FindMistakes(take)).Concat(GoodPartsChanged())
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
        var read = new BodyAngles(take.Body with { HasUprightAngles = false });
        foreach (var part in take.Body.Joints.Select(j => j.Part))
        {
            if (take.Body.NormalRangeOf(part) is not { } limit) continue;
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
        var held = new Dictionary<string, (int Places, Finding Worst)>();
        foreach (var (a, b) in pairs)
        {
            var normal = take.Body.WhoOf(a) == take.Body.WhoOf(b) ? Overlap(rest, a, b) : 0;
            var together = CarriedBetween(take.Body.WhoOf(a), take.Body.WhoOf(b));
            var (inner, outer) = _skeleton.Trunk.Contains(a) ? (a, b) : (b, a);
            var size = Math.Min(SizeAt(a), SizeAt(b));
            var least = size * (_skeleton.ShareAJoint(a, b) || _shapes[a].Beside.Contains(b) || together is not null ? DeepCrossing : SmallCrossing);
            foreach (var run in Runs(times, worlds.Select(w => (double)Overlap(w, a, b, least + normal - Rounding) - normal).ToList(), least, ShortGap))
            {
                var found = new Finding(
                    run.Worst >= size * DeepCrossing * 1.5 && together is null ? Level.Problem : Level.Look, "through", outer, run.From, run.To, run.At, run.Worst,
                    Text($"{outer} goes {run.Worst:0.00} into {inner}"));
                if (together is null) yield return found;
                else held[together] = held.TryGetValue(together, out var known) ? (known.Places + 1, known.Worst.Amount >= found.Amount ? known.Worst : found) : (1, found);
            }
        }
        foreach (var (who, (places, worst)) in held)
            yield return worst with { Text = places == 1 ? worst.Text : $"{who} and the one that carries it go into each other in {places} places, the worst: {worst.Text}" };
    }

    private float Overlap(Dictionary<string, Xf> world, string a, string b, double enough = 0) =>
        PartShape.Overlap(world[a], _shapes[a], world[b], _shapes[b], (float)enough);

    private IEnumerable<Finding> BladeCrossings()
    {
        var times = take.Times(CrossingRate);
        var worlds = times.Select(take.Place).ToList();
        foreach (var (blade, steel) in take.Body.Blades.Select(b => (b, PartShape.OfBox(b.Size))))
            foreach (var (part, shape) in _shapes)
            {
                if (blade.Object is null && (part == blade.Owner || part == _skeleton.ParentOf(blade.Owner))) continue;
                var least = SizeAt(part) * BladeCrossing;
                var depths = worlds.Select((w, i) => ObjectCheck.IsHolding(take, blade, part, times[i]) ? 0 : (double)PartShape.Overlap(w[blade.Owner] * blade.Offset, steel, w[part], shape, (float)(least - Rounding))).ToList();
                foreach (var run in Runs(times, depths, least))
                    yield return new Finding(Level.Problem, "through", ObjectCheck.LimbOf(take, blade, run.At), run.From, run.To, run.At, run.Worst,
                        Text($"{ObjectCheck.NameOf(take, blade)} goes {run.Worst:0.00} into {part}"));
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
            foreach (var run in Runs(times, depths, SizeAt(blade.Owner) * IntoFloor))
                yield return new Finding(Level.Look, "floor", ObjectCheck.LimbOf(take, blade, run.At), run.From, run.To, run.At, run.Worst,
                    Text($"{ObjectCheck.NameOf(take, blade)} goes {run.Worst:0.00} into the floor"));
        }
        var onTheSpot = new List<Finding>();
        foreach (var part in _skeleton.Ends.Where(p => take.Body.Parts.ContainsKey(p)))
        {
            var heights = worlds.Select(w => Lowest(w[part], take.Body.Parts[part]) - (double)floor).ToList();
            foreach (var run in Runs(times, worlds.Select(w => (double)(floor - _shapes[part].LowestAt(w[part]))).ToList(), SizeAt(part) * IntoFloor, ShortGap))
                yield return new Finding(Level.Look, "floor", part, run.From, run.To, run.At, run.Worst,
                    Text($"{part} goes {run.Worst:0.00} into the floor"));
            foreach (var finding in Slides(part, take.Body.Parts[part], times, worlds, heights.Zip(times, (h, t) => IsHeldBy(part, t) ? double.MaxValue : h).ToList()))
                if (!take.Loops || finding.Kind == "skim") yield return finding;
                else if (Travel.PerRound(take, take.Body.WhoOf(part)) != Vector3.Zero) yield return finding with { Text = $"{finding.Text}. The body travels, so plant it while it stands" };
                else onTheSpot.Add(finding);
        }
        foreach (var same in onTheSpot.GroupBy(f => take.Body.WhoOf(f.Part))) yield return OnTheSpot(same.ToList());
    }

    private static Finding OnTheSpot(List<Finding> slides)
    {
        var worst = slides.MaxBy(s => s.Amount)!;
        var parts = slides.OrderBy(s => s.From).Select(s => s.Part).Distinct().ToList();
        return worst with
        {
            From = slides.Min(s => s.From), To = slides.Max(s => s.To),
            Text = Text($"{string.Join(", ", parts)} {(parts.Count == 1 ? "slides" : "slide")} up to {worst.Amount:0.00} while on the floor. Right for a walk on the spot, wrong for a body that stands"),
        };
    }

    private IReadOnlyList<(string Who, Finding Found)> Hovering => _hovering ??= FindHovering().ToList();

    private IEnumerable<(string Who, Finding Found)> FindHovering()
    {
        if (take.Floor is not { } floor) yield break;
        var worlds = take.Times(Take.FrameRate).Select(take.Place).ToList();
        foreach (var body in _anatomy.Chains.Where(c => c.OnFloor && _shapes.ContainsKey(c.Parts[^1])).Select(c => c.Parts[^1]).GroupBy(take.Body.WhoOf))
        {
            var size = _sizes[body.Key];
            var ends = body.Select(part => (Part: part, Height: worlds.Min(w => _shapes[part].LowestAt(w[part])) - (double)floor)).ToList();
            var above = ends.Where(e => e.Height > size * TouchingFloor && e.Height <= size * JustAbove).ToList();
            var standing = ends.Where(e => e.Height <= size * TouchingFloor).Select(e => e.Part).ToList();
            if (above.Count == 0 || standing.Count == 0) continue;
            var closest = above.MinBy(e => e.Height);
            yield return (body.Key, new Finding(Level.Look, "floor", closest.Part, 0, take.Length, 0, closest.Height,
                Text($"{string.Join(", ", above.Select(e => e.Part))} never {(above.Count == 1 ? "gets" : "get")} down to the floor, {closest.Height:0.00} above it at the lowest, while {string.Join(", ", standing)} {(standing.Count == 1 ? "stands" : "stand")} on it. Stretch the limb, or lower the body there")));
        }
    }

    private IEnumerable<Finding> Reaches()
    {
        foreach (var stand in take.Planted)
        {
            var times = take.Times(Take.FrameRate).Where(t => t >= stand.From && t <= stand.To).ToList();
            foreach (var run in Runs(times, times.Select(t => take.Missing(stand.Part, t)).ToList(), SizeAt(stand.Part) * SmallMiss))
                yield return new Finding(run.Worst >= SizeAt(stand.Part) * BigMiss ? Level.Problem : Level.Look, "reach", stand.Part, run.From, run.To, run.At, run.Worst,
                    Text($"{stand.Part} is planted, but the limb is {run.Worst:0.00} too short or too folded to stay there. {(stand.Carries ? OtherHold : "Move the body, or plant it for a shorter time")}"));
        }
        foreach (var reach in take.Reaches)
        {
            var size = SizeAt(_anatomy.Find(reach.Point)!.Part);
            var times = take.Times(Take.FrameRate).Where(t => t > reach.From && t < reach.To).Prepend(reach.From).Append(reach.To).ToList();
            foreach (var run in Runs(times, times.Select(t => take.Missing(reach.Point, t)).ToList(), size * SmallMiss))
                yield return new Finding(run.Worst >= size * BigMiss ? Level.Problem : Level.Look, "reach", new Anatomy(take.Body).Find(reach.Point)!.Part, run.From, run.To, run.At, run.Worst,
                    Text($"{reach.Point} misses its target ({reach.InWords}) by {run.Worst:0.00}, the limb is too short or too folded. {(reach.Carries ? OtherHold : "Move the body or the target")}"));
        }
    }

    private IEnumerable<Finding> TurnsMissed()
    {
        foreach (var turn in take.Turns)
        {
            var times = take.Times(Take.FrameRate).Where(t => t > turn.From && t < turn.To).Prepend(turn.From).Append(turn.To).ToList();
            foreach (var run in Runs(times, times.Select(t => take.MissingTurn(turn.Point, t)).ToList(), turn.IsHelp ? HelpTurnMiss : SmallTurnMiss))
                yield return new Finding(run.Worst >= BigTurnMiss && !turn.IsHelp ? Level.Problem : Level.Look, "turn", new Anatomy(take.Body).Find(turn.Point)!.Part, run.From, run.To, run.At, run.Worst,
                    Text($"{turn.Point} is {run.Worst:0} degrees away from where it should face ({turn.InWords}), its joints stop at their limits. Turn the body, or allow more \"joints\""));
        }
    }

    private IEnumerable<Finding> Pushes()
    {
        const double frame = 1 / Take.FrameRate;
        if (take.Flights.Count == 0) yield break;
        foreach (var arc in take.Flights)
        {
            var carrier = take.Body.CarrierOf(arc.Who)!.Part;
            var body = NameOf(arc.Who);
            double Rising(double from) => (take.Body.MiddleOfWeight(take.Place(from + frame), arc.Who).Y - take.Body.MiddleOfWeight(take.Place(from), arc.Who).Y) / frame;
            if (arc.From >= 2 * frame && Rising(arc.From - frame) is var up && up < arc.TakeOffSpeed * LeastPush)
                yield return new Finding(Level.Look, "flight", carrier, arc.From - frame, arc.From, arc.From, arc.TakeOffSpeed - up,
                    LetsGoAt(arc.From, arc.Who) ? Text($"{body} hardly rises when it lets go at {arc.From:0.00} s, but the flight starts with {arc.TakeOffSpeed:0.0}/s upward. Let go while it still swings up, or make the flight shorter")
                        : Text($"{body} hardly rises before it leaves the ground at {arc.From:0.00} s, so nothing seems to push it. Crouch first, then \"ease\": \"accelerate\" into the pose at {arc.From:0.00}"));
            if (arc.To <= take.Length - 2 * frame && -Rising(arc.To) is var down && down < arc.LandingSpeed * LeastPush)
                yield return new Finding(Level.Look, "flight", carrier, arc.To, arc.To + frame, arc.To, arc.LandingSpeed - down,
                    Text($"{body} stops dead when it lands at {arc.To:0.00} s. Let it sink after the landing, with \"ease\": \"decelerate\" into the lowest pose"));
        }
    }

    private const string OtherHold = "Another hold carries the body too, bring the two closer together or let them overlap for a shorter time";

    private IEnumerable<Finding> Pulls()
    {
        var size = Math.Max(1e-6, take.Body.Size);
        foreach (var start in take.CarryStarts.Where(s => s.Distance >= size * SmallPull && !take.Flights.Any(f => f.Who == take.Body.WhoOf(s.Part) && Math.Abs(f.To - s.At) < 1 / Take.FrameRate)))
            yield return new Finding(start.Distance >= size * BigPull ? Level.Problem : Level.Look, "carry", start.Part, Math.Max(0, start.At - start.Seconds), start.At, start.At, start.Distance,
                Text($"{NameOf(take.Body.WhoOf(start.Part))} is pulled {start.Distance:0.00} in {start.Seconds:0.00} s when {start.Point} takes hold at {start.At:0.00} s. Pose it so that {start.Point} is already there, or give it more time"));
    }

    private string? CarriedBetween(string a, string b) => a == b ? null
        : take.Carried.Where(c => (c.Who ?? "", take.Body.WhoOf(_anatomy.Find(c.On)!.Part)) is var pair && (pair == (a, b) || pair == (b, a))).Select(c => c.Name).FirstOrDefault();

    private bool IsCarried(string who, double time) => take.Carried.Any(c => (c.Who ?? "") == who && time >= c.From && time <= c.To);

    private string NameOf(string who) => who.Length == 0 ? "The body" : who;

    private string WhoOf(Reach reach) => take.Body.WhoOf(_anatomy.Find(reach.Point)!.Part);

    private bool LetsGoAt(double time, string who) => take.Reaches.Any(r => r.Carries && WhoOf(r) == who && Math.Abs(r.To - time) < 1 / Take.FrameRate);

    private bool IsHeldBy(string part, double time) => take.Reaches.Any(r => r.Carries && time >= r.From && time <= r.To && _anatomy.Find(r.Point)!.Part == part);

    private bool IsHeldAbove(double time, Dictionary<string, Xf> world, double floor, string who) => take.Reaches.Where(r => r.Carries && WhoOf(r) == who && time >= r.From && time <= r.To)
        .Select(r => _anatomy.Find(r.Point)!).Any(p => (world[p.Part] * p.Offset).Position.Y > floor + _sizes[who] * TouchingFloor);

    private IEnumerable<Finding> Unbalanced() => take.Body.Everyone.SelectMany(m => Unbalanced(m.Name));

    private IEnumerable<Finding> Unbalanced(string who)
    {
        if (Hovering.Any(h => h.Who == who)) yield break;
        if (take.Floor is not { } floor || take.Body.PartsOf(who).Take(2).Count() < 2) yield break;
        if (take.Planted.All(p => take.Body.WhoOf(p.Part) != who) && !_anatomy.Chains.Any(c => c.OnFloor && take.Body.WhoOf(c.Parts[0]) == who)) yield break;
        var times = take.Times(Take.FrameRate);
        var beyond = times.Select(t => IsCarried(who, t) || take.Flights.Any(f => f.Who == who && t > f.From && t < f.To) || take.Place(t) is var world && IsHeldAbove(t, world, floor, who) ? 0
            : Balance.Beyond(take.Body, world, floor, take.Planted.Where(p => t >= p.From && t <= p.To).Select(p => p.Part).ToList(), (float)(_sizes[who] * TouchingFloor), who) ?? 0).ToList();
        foreach (var run in Runs(times, beyond, _sizes[who] * OffBalance).Where(r => r.To - r.From >= LongOffBalance))
            yield return new Finding(Level.Look, "balance", take.Body.CarrierOf(who)?.Part ?? take.Body.PartsOf(who).First().Key, run.From, run.To, run.At, run.Worst,
                Text($"The weight of {(who.Length == 0 ? "the body" : who)} is {run.Worst:0.00} beyond what it stands on, it would tip over. Shift the body back, or move a foot or hand under it"));
    }

    private IEnumerable<Finding> Slides(string part, Vector3 size, IReadOnlyList<double> times, List<Dictionary<string, Xf>> worlds, List<double> heights)
    {
        var body = SizeAt(part);
        var touching = body * TouchingFloor;
        var onTheSpot = take.Loops && Travel.PerRound(take, take.Body.WhoOf(part)) == Vector3.Zero;
        for (var start = 0; start < times.Count; start++)
        {
            if (heights[start] > touching) continue;
            var end = start;
            while (end + 1 < times.Count && heights[end + 1] <= touching) end++;
            var slips = Enumerable.Range(start + 1, end - start).Select(i => Slip(worlds[i - 1][part], worlds[i][part], size, (float)(body * SameHeight))).ToList();
            var (landed, lifted) = (start, end);
            if (!onTheSpot && end - start < times.Count - 1)
            {
                bool IsFast(int i) => Flat(slips[i - start - 1]) >= FastFoot * body * (times[i] - times[i - 1]);
                if (start > 0 || take.Loops) while (landed < end && IsFast(landed + 1)) landed++;
                if (end < times.Count - 1 || take.Loops) while (lifted > landed && IsFast(lifted)) lifted--;
            }
            foreach (var (from, to, words) in landed == end ? [(start, end, "in passing. Lift it higher")] : new[] { (start, landed, "before it lands. Keep it higher until then"), (lifted, end, "when it lifts off. Lift it earlier, or faster") })
            {
                var skimmed = slips.Skip(from - start).Take(to - from).Sum(Flat);
                if (skimmed >= body * (times[to] - times[from] >= SeenSkim ? LongSkim : FarSkim))
                    yield return new Finding(Level.Look, "skim", part, times[from], times[to], times[from], skimmed, Text($"{part} skims the floor for {skimmed:0.00} {words}"));
            }
            var (far, farAt, path, slipped) = (0.0, landed, 0.0, Vector3.Zero);
            for (var i = landed + 1; i <= lifted; i++)
            {
                var slip = slips[i - start - 1];
                path += Flat(slip);
                slipped += slip;
                if (Flat(slipped) > far) (far, farAt) = (Flat(slipped), i);
            }
            if (far >= body * Slide)
                yield return new Finding(Level.Look, "slide", part, times[landed], times[lifted], times[farAt], far,
                    Text($"{part} slides {far:0.00} away while on the floor, {path:0.00} in total"));
            start = end;
        }
    }

    private static Vector3 Slip(Xf before, Xf after, Vector3 size, float sameHeight)
    {
        var corners = Enumerable.Range(0, 8).Select(i => Box.Corner(size, i))
            .Select(c => (Height: (before.Apply(c).Y + after.Apply(c).Y) / 2, Moved: after.Apply(c) - before.Apply(c))).ToList();
        var lowest = corners.Min(c => c.Height);
        var touching = corners.Where(c => c.Height < lowest + sameHeight).ToList();
        return touching.Aggregate(Vector3.Zero, (sum, c) => sum + c.Moved) / touching.Count;
    }

    public IEnumerable<Finding> GoodPartsChanged()
    {
        foreach (var (mark, then) in good ?? [])
        {
            var (from, to) = (mark.Target.From ?? 0, mark.Target.To ?? then.Length);
            var times = then.Times(Take.FrameRate).Where(t => t > from && t < to).Prepend(from).Append(to).Distinct().ToList();
            var parts = mark.Target.AllParts.Select(named => take.Body.Props.FirstOrDefault(p => p.PlaceName == named) is { } piece ? take.Body.Objects.FirstOrDefault(o => o.Id == piece.Object)?.Limb ?? piece.Owner : named).ToList();
            var worst = (Part: "", Time: from, Degrees: 0.0, Distance: 0.0);
            foreach (var time in times)
            {
                var (now, was) = (take.Pose(Math.Min(time, take.Length)), then.Pose(time));
                foreach (var name in parts.Count == 0 ? take.Body.Joints.Select(j => j.Part) : parts)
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

    internal readonly record struct Streak(double From, double To, double At, int Index, double Worst);

    internal static IEnumerable<Streak> Runs(IReadOnlyList<double> times, List<double> values, double limit, double gap = 0)
    {
        for (var start = 0; start < times.Count; start++)
        {
            if (values[start] < limit) continue;
            var (end, worst) = (start, start);
            for (var next = start + 1; next < times.Count && (next == end + 1 || times[next] - times[end] <= gap); next++)
            {
                if (values[next] < limit) continue;
                end = next;
                if (values[end] > values[worst]) worst = end;
            }
            yield return new Streak(times[start], times[end], times[worst], worst, values[worst]);
            start = end;
        }
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
