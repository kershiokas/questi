using System.Numerics;

namespace Questi.Core;

public sealed record StackedMove(string Name, Take Take, Layering Layering);

public sealed class LayerMix
{
    private const double SameLength = 1e-3;
    private const double SameMoment = 1e-9;
    private const int IdsPerLevel = 100_000;
    private const int MostSolved = 64;

    private readonly record struct Round(double Later, int Number, double From, double To, double Every);

    private readonly IReadOnlyList<StackedMove> _moves;
    private readonly IReadOnlyList<Strand> _strands;
    private readonly IReadOnlyList<HashSet<string>?> _used;
    private readonly IReadOnlyList<HashSet<string>> _replaced;
    private readonly Take _top;
    private readonly Rig _body;
    private readonly Rig _asPlaced;
    private readonly Anatomy _anatomy;
    private readonly IReadOnlyDictionary<string, Vector3> _ways;
    private readonly IReadOnlyList<IReadOnlyList<RigObject>> _objects;
    private readonly Dictionary<string, Solved> _solved = [];

    private sealed record Solved(InverseKinematics Solver, IReadOnlyList<Planted> Planted, IReadOnlyList<Reach> Reaches, IReadOnlyList<Turn> Turns, IReadOnlyList<ObjectHold> Objects);

    public LayerMix(IReadOnlyList<StackedMove> bottomFirst)
    {
        _moves = bottomFirst;
        _top = bottomFirst[^1].Take;
        _strands = bottomFirst.Select(m => Strand.Of(m.Take)).ToList();
        _used = bottomFirst.Select(m => m.Layering.Parts?.ToHashSet()).ToList();
        _replaced = bottomFirst.Select((_, level) => bottomFirst.Skip(level + 1).Where(m => !m.Layering.Additive).SelectMany(m => m.Layering.Parts ?? m.Take.Body.Joints.Select(j => j.Part)).ToHashSet()).ToList();
        Fits = _top.Loops && _strands.All(s => s.Loops && FitsInto(s.Length, _top.Length));
        var (body, kept) = Together();
        (_asPlaced, _objects) = (body, kept);
        _body = body;
        _anatomy = new Anatomy(_body);
        _ways = _body.Everyone.Where(m => _strands[0].Body.Everyone.Any(o => o.Name == m.Name)).ToDictionary(m => m.Name, m => _strands[0].WayOf(m.Name));
    }

    public bool Fits { get; }

    public static bool FitsInto(double length, double whole) => Math.Round(whole / length) is >= 1 and var rounds && Math.Abs(rounds * length - whole) <= SameLength;

    private Strand Bottom => _strands[0];

    public Take Mixed(Func<double>? passed = null)
    {
        var first = SolvedAfter(0);
        Solved Now() => passed is null || Fits ? first : SolvedAfter(passed());
        var tracks = first.Solver.Tracks;
        return _top with
        {
            Body = _body.WithLoose(tracks.Select(t => t.Object.Id).ToHashSet()) with { AsPlaced = _asPlaced },
            Used = null, Written = null, WrittenMoments = null, Repeats = [], CarryStarts = [],
            Loops = Fits, Travels = Fits && Bottom.Travels, Floor = (float?)Bottom.Floor ?? _top.Floor,
            Pose = time => Now().Solver.Pose(time),
            Missing = (point, time) => Now().Solver.Missing(point, time), MissingTurn = (point, time) => Now().Solver.MissingTurn(point, time),
            Targets = _ => [], TurnTargets = _ => [],
            Planted = first.Planted, Reaches = first.Reaches, Turns = first.Turns,
            Flights = FlightsInside(), Carried = Bottom.Carried.Where(_ => FitsInto(Bottom.Length, _top.Length) && FitsInto(_top.Length, Bottom.Length)).Where(c => Knows(c.On) && _body.Everyone.Any(m => m.Name == (c.Who ?? ""))).ToList(),
            ObjectTracks = tracks, ObjectHolds = first.Objects,
        };
    }

    public Take InPlace(Func<double>? passed = null)
    {
        var mixed = Mixed(passed);
        var ways = _ways.Where(w => w.Value != Vector3.Zero).ToList();
        return ways.Count == 0 ? mixed : mixed with
        {
            Travels = false,
            Pose = time => ways.Aggregate(mixed.Pose(time), (pose, w) => _body.Shifted(pose, w.Value * (float)(-time / Bottom.Length), w.Key)),
        };
    }

    public IEnumerable<string> FindProblems()
    {
        var (upper, own) = (_moves[^1], _strands[^1]);
        if (upper.Layering.Additive)
        {
            var written = new List<string>();
            if (own.Flights.Count > 0) written.Add("\"flight\"");
            if (own.Carried.Count > 0) written.Add("\"carried\"");
            if (own.Travels) written.Add("\"travel\"");
            if (own.Planted.Any(p => p.Carries) || own.Reaches.Any(r => r.Carries)) written.Add("\"carries\"");
            if (written.Count > 0) yield return $"{string.Join(" and ", written)} have no effect in an additive move, write them in \"{_moves[0].Name}\"";
        }
        foreach (var problem in FindLengthProblems()) yield return problem;
    }

    public IEnumerable<string> FindLengthProblems()
    {
        var (upper, own) = (_moves[^1], _strands[^1]);
        foreach (var (below, strand) in _moves.Zip(_strands).SkipLast(1))
            if (own.Loops && strand.Loops && !FitsInto(strand.Length, own.Length))
                yield return FormattableString.Invariant($"{upper.Name} takes {own.Length:0.###} s, a round of {below.Name} {strand.Length:0.###} s, so they drift apart. Use {string.Join(" or ", new[] { 1, 2 }.Select(n => $"{Whole(strand.Length, own.Length) * n:0.###}"))} s");
            else if (upper.Layering.Additive && !strand.Loops && Math.Abs(strand.Length - own.Length) > SameLength)
                yield return FormattableString.Invariant($"{upper.Name} takes {own.Length:0.###} s, {below.Name} {strand.Length:0.###} s. Use {strand.Length:0.###} s");
    }

    private static double Whole(double length, double wanted) => Math.Max(1, Math.Round(wanted / length)) * length;

    private Solved SolvedAfter(double passed)
    {
        var ahead = _strands.Select((s, level) => Fits || level == _strands.Count - 1 ? 0 : Math.Round(passed - Math.Floor(passed / s.Length + SameMoment) * s.Length, 4)).ToList();
        var key = string.Join(" ", ahead);
        if (_solved.TryGetValue(key, out var known)) return known;
        if (_solved.Count >= MostSolved) _solved.Clear();
        return _solved[key] = Solve(ahead);
    }

    private Solved Solve(IReadOnlyList<double> ahead)
    {
        var (planted, reaches, turns, objects) = (new List<Planted>(), new List<Reach>(), new List<Turn>(), new List<ObjectHold>());
        for (var level = 0; level < _strands.Count; level++)
        {
            var strand = _strands[level];
            var adds = level > 0 && _moves[level].Layering.Additive;
            LayerSpot SpotFor(string who, Round round) => new(level, false, round.Every, WayFor(level, who), level == 0 ? Vector3.Zero : _ways.GetValueOrDefault(who) / (float)Bottom.Length);
            Vector3 Moved(string who, Round round) => level > 0 ? Vector3.Zero : _ways.GetValueOrDefault(who) * (float)(round.Number - ahead[0] / Bottom.Length);
            foreach (var stand in strand.Planted.Where(p => IsKept(level, p.Part, null, null)))
                foreach (var round in Rounds(level, ahead[level], stand.From, stand.To))
                {
                    var moved = Moved(_body.WhoOf(stand.Part), round);
                    planted.Add(stand with { From = round.From, To = round.To, Carries = stand.Carries && !adds, Place = stand.Place is { } p ? [p[0] + moved.X, p[1] - moved.Z] : null, Spot = SpotFor(_body.WhoOf(stand.Part), round) });
                }
            foreach (var reach in strand.Reaches.Where(r => IsKept(level, r.Point, r.On, r.Joints)))
                foreach (var round in Rounds(level, ahead[level], reach.From, reach.To))
                {
                    var who = _body.WhoOf(_anatomy.Find(reach.Point)!.Part);
                    var moved = reach.On is null ? Moved(who, round) : Vector3.Zero;
                    var difference = adds && reach.On is null && (reach.Place ?? (object?)reach.Path) is not null;
                    if (Inside(round, reach.Point, reach.On) is not { } inside) continue;
                    reaches.Add(reach with
                    {
                        From = inside.From, To = inside.To, Carries = reach.Carries && !adds, Place = reach.Place is { } place && reach.On is null ? Shifted(place, moved) : reach.Place,
                        Path = reach.Path?.Select(p => Shifted(p.Length == 4 ? [p[0], p[1], p[2], p[3] + round.Later] : p, moved)).ToArray(),
                        Spot = difference ? new LayerSpot(level, true, round.Every) : SpotFor(who, round),
                    });
                }
            foreach (var turn in strand.Turns.Where(t => IsKept(level, t.Point, t.Other, t.Joints ?? 1)))
                foreach (var round in Rounds(level, ahead[level], turn.From, turn.To))
                {
                    var who = _body.WhoOf(_anatomy.Find(turn.Point)!.Part);
                    if (Inside(round, turn.Point, turn.Other) is not { } inside) continue;
                    turns.Add(turn with { From = inside.From, To = inside.To, Place = turn.Place is { } place && turn.On is null ? Shifted(place, Moved(who, round)) : turn.Place, Spot = SpotFor(who, round) });
                }
            objects.AddRange(HoldsOf(level, ahead[level]));
        }
        var solver = InverseKinematics.Of(_body, _anatomy, _top.Length, Bottom.Floor ?? _top.Floor, planted, reaches, turns, objects, KeysInside(ahead), time => Raw(time, ahead), Fits);
        return new Solved(solver, planted.Select(p => p with { From = Math.Max(0, p.From), To = Math.Min(_top.Length, p.To) }).Where(p => p.To > p.From).ToList(),
            reaches.Select(r => r with { From = Math.Max(0, r.From), To = Math.Min(_top.Length, r.To) }).Where(r => r.To > r.From).ToList(),
            turns.Select(t => t with { From = Math.Max(0, t.From), To = Math.Min(_top.Length, t.To) }).Where(t => t.To > t.From).ToList(), objects);
    }

    private Vector3 WayFor(int level, string who) => level == 0 ? _ways.GetValueOrDefault(who) : Vector3.Zero;

    private static double[] Shifted(double[] place, Vector3 by) => [place[0] + by.X, place[1] + by.Y, place[2] - by.Z, .. place[3..]];

    private Round? Inside(Round round, string point, string? on) => Fits || _anatomy.Find(point)?.Object is null && (on is null || _anatomy.Find(on)?.Object is null) ? round
        : round with { From = Math.Max(0, round.From), To = Math.Min(_top.Length, round.To) } is var inside && inside.To > inside.From ? inside : null;

    private IEnumerable<Round> Rounds(int level, double ahead, double from, double to)
    {
        var strand = _strands[level];
        var (length, whole) = (strand.Length, strand.Loops && to - from >= strand.Length - 1e-6);
        if (Fits)
        {
            var count = (int)Math.Round(_top.Length / length);
            if (count == 1) return [new Round(0, 0, from, to, 0)];
            return whole ? [new Round(0, 0, from, from + _top.Length, length)] : Enumerable.Range(0, count).Select(n => new Round(n * length, n, from + n * length, to + n * length, 0));
        }
        if (level == _strands.Count - 1 && !strand.Loops) return [new Round(0, 0, from, to, 0)];
        var (first, last) = (-1, (int)Math.Ceiling((ahead + _top.Length) / length));
        double Later(int round) => round * length - ahead;
        return whole ? [new Round(Later(first), first, from + Later(first), from + Later(last + 1), length)]
            : Enumerable.Range(first, last - first + 1).Select(n => new Round(Later(n), n, from + Later(n), to + Later(n), 0));
    }

    private IEnumerable<ObjectHold> HoldsOf(int level, double ahead)
    {
        var known = _objects[level].Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entries in _strands[level].Objects.Where(o => known.Contains(o.Object) && (o.On is null || o.On.All.All(_body.Parts.ContainsKey))).GroupBy(o => o.Object, StringComparer.OrdinalIgnoreCase))
        {
            var all = entries.SelectMany(e => Rounds(level, ahead, e.From, e.From).Select(r => e with
            {
                From = r.From, Place = e.Place is { } place ? Shifted(place, WayFor(level, _body.WhoOf(_anatomy.Find(e.Object)!.Part)) * (float)(r.Number - ahead / _strands[level].Length)) : null,
            })).OrderBy(e => e.From).ToList();
            if (all.LastOrDefault(e => e.From < 0) is { Flight: false } before && all.All(e => e.From != 0)) yield return before with { From = 0, Approach = null };
            foreach (var entry in all.Where(e => e.From >= 0 && e.From < _top.Length)) yield return entry;
        }
    }

    private bool Knows(string name) => _anatomy.Find(name) is not null;

    private bool IsKept(int level, string name, string? other, int? count)
    {
        if (!Knows(name) || other is not null && !Knows(other)) return false;
        var part = _anatomy.Find(name)!.Part;
        var limb = _anatomy.LimbOf(part);
        var above = _anatomy.UpFrom(part);
        var joints = (count is { } wanted ? above.Take(wanted) : above.TakeWhile(limb.Contains)).ToList();
        return joints.Count > 0 && !_replaced[level].Contains(joints[^1]) && (_used[level] is not { } used || joints.All(used.Contains));
    }

    private IEnumerable<double> KeysInside(IReadOnlyList<double> ahead) =>
        _strands.SelectMany((s, level) => s.Keys.SelectMany(k => Rounds(level, ahead[level], k, k).Select(r => r.From))).Where(t => t >= 0 && t <= _top.Length).Select(t => Math.Round(t, 4)).Distinct().Order().ToList();

    private Dictionary<string, Xf> Raw(double time, IReadOnlyList<double> ahead)
    {
        var (from, number) = Inside(0, time + ahead[0]);
        IReadOnlyDictionary<string, Xf> below = Bottom.Pose(from);
        foreach (var (who, way) in _ways)
            if (way != Vector3.Zero) below = Bottom.Body.Shifted(below, way * (float)(number - ahead[0] / Bottom.Length), who);
        var pose = below.Where(p => _body.Parts.ContainsKey(p.Key) || _anatomy.UpFrom(p.Key).Count > 0).Where(p => _used[0] is not { } own || own.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        for (var level = 1; level < _strands.Count; level++) Put(level, Inside(level, time + ahead[level]).Time, time, pose);
        return pose;
    }

    private void Put(int level, double own, double time, Dictionary<string, Xf> pose)
    {
        var strand = _strands[level];
        if (_moves[level].Layering.Additive)
        {
            foreach (var (part, change) in strand.Changes(own))
                if (_used[level]?.Contains(part) != false)
                {
                    var now = pose.GetValueOrDefault(part, Xf.Identity);
                    pose[part] = new Xf(now.Position + change.Move, strand.Angles.Added(part, now.Rotation, change.Angles));
                }
            return;
        }
        var above = strand.Pose(own);
        foreach (var part in _used[level] ?? _body.Joints.Select(j => j.Part).ToHashSet())
        {
            pose.Remove(part);
            if (above.TryGetValue(part, out var place)) pose[part] = place;
        }
        foreach (var (who, way) in _ways)
            if (way != Vector3.Zero && _body.CarrierOf(who) is { } carrier && _used[level]?.Contains(carrier.Part) != false)
                pose[carrier.Part] = _body.Shifted(new Dictionary<string, Xf> { [carrier.Part] = pose.GetValueOrDefault(carrier.Part, Xf.Identity) }, way * (float)(time / Bottom.Length), who)[carrier.Part];
    }

    private (double Time, int Round) Inside(int level, double time)
    {
        var strand = _strands[level];
        if (level == _strands.Count - 1 && !strand.Loops) return (time, 0);
        var round = Math.Abs(time) < SameMoment ? 0 : (int)Math.Floor((time - SameMoment) / strand.Length);
        return (time - round * strand.Length, round);
    }

    private List<FlightArc> FlightsInside() => Fits || !Bottom.Loops ? Bottom.Flights.SelectMany(f => Rounds(0, 0, f.From, f.To).Select(r => f with
    {
        From = r.From, To = r.To, Start = f.Start + _ways.GetValueOrDefault(f.Who) * r.Number, End = f.End + _ways.GetValueOrDefault(f.Who) * r.Number,
    })).Where(f => f.From >= 0 && f.To <= _top.Length + SameLength && _body.Everyone.Any(m => m.Name == f.Who)).ToList() : [];

    private Rig WithoutDoubles(Rig top)
    {
        var doubles = top.Objects.Where(item => _strands[^1].Objects.All(o => !o.Object.Equals(item.Name, StringComparison.OrdinalIgnoreCase))
            && _strands.SkipLast(1).Select((s, level) => (s.Body.Objects, Level: level)).Any(s => !_replaced[s.Level].Contains(item.Limb) && _used[s.Level]?.Contains(item.Limb) != false && s.Objects.Any(o => IsSame(o, item)))).ToList();
        if (doubles.Count == 0) return top;
        bool Goes(int? id) => doubles.Any(d => d.Id == id);
        return top with { Objects = top.Objects.Where(o => !Goes(o.Id)).ToList(), Props = top.Props.Where(p => !Goes(p.Object)).ToList(), ObjectPoints = top.ObjectPoints.Where(p => !Goes(p.Object)).ToList() };
    }

    private static bool IsSame(RigObject one, RigObject other) => one.Name == other.Name && one.Model == other.Model && one.Limb == other.Limb && one.Size == other.Size
        && Vector3.Distance(one.Offset.Position, other.Offset.Position) < 1e-3f && one.Offset.DegreesTo(other.Offset) < 0.1;

    private (Rig Body, IReadOnlyList<IReadOnlyList<RigObject>> Kept) Together()
    {
        var top = WithoutDoubles(_strands[^1].Body);
        var kept = new IReadOnlyList<RigObject>[_strands.Count];
        kept[^1] = top.Objects;
        var (props, objects, points) = (top.Props.ToList(), top.Objects.ToList(), top.ObjectPoints.ToList());
        for (var level = _strands.Count - 2; level >= 0; level--)
        {
            var (own, shift) = (_strands[level].Body, IdsPerLevel * (_strands.Count - 1 - level));
            bool Stays(RigObject item) => top.Parts.ContainsKey(item.Limb) && !_replaced[level].Contains(item.Limb) && _used[level]?.Contains(item.Limb) != false && objects.All(o => !o.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase));
            var (stays, goes) = (own.Objects.Where(Stays).ToList(), own.Objects.Where(o => !Stays(o)).ToList());
            kept[level] = stays.Select(o => o with { Id = o.Id + shift }).ToList();
            var ids = stays.Select(o => (int?)o.Id).ToHashSet();
            props.AddRange(own.Props.Where(p => p.Object is not null && ids.Contains(p.Object)).Select(p => p with { Object = p.Object + shift }));
            points.AddRange(own.ObjectPoints.Where(p => top.Parts.ContainsKey(p.Part) && (p.Object is { } id ? ids.Contains(id) : goes.All(o => !p.Name.Contains(o.Name, StringComparison.OrdinalIgnoreCase))))
                .Select(p => p with { Object = p.Object + shift }).Where(p => points.All(o => !o.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))).ToList());
            objects.AddRange(kept[level]);
        }
        var solvedLike = _strands.FirstOrDefault(s => s.HasHolds)?.Body;
        var knowsAll = solvedLike?.LimitsAtSaving is { } limits && top.Everyone.All(m => limits.ContainsKey(m.Body.Name));
        return (top with { Props = props, Objects = objects, ObjectPoints = points, LimitsAtSaving = knowsAll ? solvedLike!.LimitsAtSaving : null, HasUprightAngles = solvedLike?.HasUprightAngles == true }, kept);
    }
}
