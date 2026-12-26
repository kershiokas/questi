using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public sealed record Planted(string Part, double From, double To, double[]? Place = null, bool Toes = false, bool Carries = false)
{
    internal LayerSpot Spot { get; init; }
}

public sealed record Reach(string Point, double From, double To, double[]? Place = null, string? On = null, int? Joints = null, double? Blend = null,
    double[][]? Path = null, Ease Ease = Ease.Smooth, bool Carries = false)
{
    internal double? Leaving { get; init; }

    public bool TakesOver { get; init; }

    internal bool Joins { get; init; }

    internal LayerSpot Spot { get; init; }

    public string InWords => Spot.Adds ? $"moved from where it is{(Path is null ? "" : " along a path")}" : Path is not null ? $"along a path of {Path.Length} places{(On is null ? "" : $" on {On}")}" : On is not null ? $"on {On}" : Place is { } place
        ? string.Create(CultureInfo.InvariantCulture, $"at {place[0]:0.##} {place[1]:0.##} {place[2]:0.##}") : "stays where it is";

    public Reach Moved(Func<double, double> moved) => this with
    {
        From = moved(From), To = moved(To), Path = Path?.Select(p => p.Length == 4 ? [p[0], p[1], p[2], moved(p[3])] : p).ToArray(),
    };
}

public readonly record struct ReachTarget(string Point, Vector3 Place, Vector3 Now, double Missing, IReadOnlyList<Vector3>? Path = null);

public sealed partial class InverseKinematics
{
    public const double UsualBlend = 0.12;
    public const double LongestBlend = 2;

    private const double SameSpot = 0.02;
    private const double LeastGap = 0.1;
    private const float HighestHeel = 1.2f;
    private const float FlatShape = 1.05f;

    private readonly record struct Anchor(Vector3 Place, float Heading, Quaternion Facing = default);

    private sealed class Pull
    {
        public required string Name { get; init; }
        public required string Kind { get; init; }
        public required double From { get; set; }
        public required double To { get; set; }
        public double WrittenFrom { get; private set; }
        public Pull? Original { get; private set; }
        public int Round { get; private set; }
        public bool Always { get; private set; }
        public required double Blend { get; init; }
        public double? Leaving { get; init; }
        public double Leave => Leaving ?? Blend;
        public required IReadOnlyList<Joint> Joints { get; init; }
        public required string Part { get; init; }
        public required Vector3 End { get; set; }
        public (ObjectTrack Track, int Index, Xf Point)? Found { get; set; }
        public ObjectTrack? Moves { get; init; }
        public Xf? Resting { get; set; }
        public Planted? Stand { get; init; }
        public Reach? Reach { get; init; }
        public Turn? Turn { get; init; }
        public Quaternion Facing { get; set; } = Quaternion.Identity;
        public BodyPoint? On { get; init; }
        public PlacePath? Path { get; init; }
        public bool Flat { get; init; }
        public LayerSpot Spot { get; init; }
        public JointChain? Chain { get; set; }
        public Pull? Before { get; set; }
        public Pull? After { get; set; }
        public Anchor? Anchor { get; set; }
        public Xf? Correction { get; set; }

        public bool Joins => Reach is { Joins: true } || Turn is { Joins: true };

        public bool TakesOver => Reach is { TakesOver: true } || Turn is { TakesOver: true };

        public bool Carries => Stand is { Carries: true } || Reach is { Carries: true };

        public bool GoesOn => Before is { } before && before.Kind == Kind && From - before.To < SameSpot;

        public Pull Written()
        {
            WrittenFrom = From;
            return this;
        }

        public IEnumerable<Pull> InEveryRound(double length)
        {
            if (To - From >= length - 1e-6)
            {
                (Always, From, To) = (true, -length, 2 * length);
                return [this];
            }
            return new[] { -1, 1 }.Select(Later).Where(p => p.From - p.Blend < length && p.To + p.Leave > 0).Prepend(this);

            Pull Later(int round)
            {
                var copy = (Pull)MemberwiseClone();
                (copy.Original, copy.Round, copy.From, copy.To) = (this, round, From + round * length, To + round * length);
                return copy;
            }
        }

        public bool Shares(Pull other) => Spot.Level == other.Spot.Level && Joints.Any(other.Joints.Contains) && !Together(this, other);
    }

    private readonly Rig _body;
    private readonly double _length;
    private readonly float _floor;
    private readonly bool _loops;
    private readonly Dictionary<string, Vector3> _travels = [];
    private readonly HashSet<Pull> _finding = [];
    private readonly HashSet<Pull> _correcting = [];
    private readonly Func<double, Dictionary<string, Xf>> _raw;
    private readonly Dictionary<string, Joint> _joints;
    private readonly Dictionary<string, Xf> _rest;
    private readonly Anatomy _anatomy;
    private readonly BodyAngles _angles;
    private readonly List<Pull> _pulls;
    private readonly IReadOnlyList<ObjectTrack> _tracks;
    private readonly Dictionary<string, Followed> _followed = [];

    private InverseKinematics(Rig body, Anatomy anatomy, double length, double? floor, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches,
        IReadOnlyList<Turn> turns, IReadOnlyList<ObjectHold> objects, Func<double, Dictionary<string, Xf>> raw, bool loops = false)
    {
        (_body, _anatomy, _length, _floor, _raw, _loops) = (body, anatomy, length, (float)(floor ?? 0), raw, loops);
        _joints = body.Joints.ToDictionary(j => j.Part);
        _angles = new BodyAngles(body);
        _rest = body.RestOnItsOwn();
        _tracks = ObjectTrack.AllOf(body, anatomy, objects, length, loops, floor, (time, limb) => WorldOf(Solve(time, _pulls!.Count, null, null, NeededFor(limb)), limb),
            PosedFor, reaches.Where(r => Touches(r, anatomy, body)).Select(r => r.On!));
        if (_tracks.Count > 0 || turns.Any(t => t.Spot.Along != Vector3.Zero)) _raw = time => new TimedPose(raw(time), time);
        _pulls = planted.Select(PullOf).Concat(reaches.Select(PullOf)).Concat(turns.Select(PullOf)).Select(p => p.Written())
            .SelectMany(p => loops ? p.InEveryRound(length) : [p]).OrderBy(p => p.From).ToList();
        if (loops)
            foreach (var member in body.Everyone)
                if (body.CarrierOf(member.Name) is { } carrier) _travels[member.Name] = TravelBetween(WorldOf(raw(0), carrier.Part), WorldOf(raw(length), carrier.Part));
        foreach (var pull in _pulls)
        {
            var rivals = _pulls.Where(p => p != pull && p.Shares(pull)).ToList();
            pull.Before = rivals.Where(r => r.From < pull.From).MaxBy(r => r.To);
            pull.After = rivals.Where(r => r.From > pull.From).MinBy(r => r.From);
        }
    }

    public static InverseKinematics Of(Rig body, Anatomy anatomy, double length, double? floor, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches,
        IReadOnlyList<Turn> turns, IReadOnlyList<ObjectHold> objects, IEnumerable<double> keys, Func<double, Dictionary<string, Xf>> raw, bool loops = false)
    {
        var solver = new InverseKinematics(body, anatomy, length, floor, planted, reaches, turns, objects, raw, loops);
        solver.Sort([]);
        var samples = keys.Select(raw).Prepend([]).ToList();
        solver.FindGrips(Build);
        foreach (var pull in solver._pulls) solver.AnchorOf(pull);
        return solver;

        void Build(IEnumerable<Pull> pulls)
        {
            foreach (var kind in pulls.Where(p => p.Turn is null).GroupBy(p => p.Kind).ToList())
            {
                var (joints, end) = (kind.First().Joints, kind.First().End);
                var still = solver._pulls.Where(p => p.Turn is not null && kind.Any(k => Together(k, p) && MeetsInTime(k, p))).Select(p => p.Part).ToHashSet();
                var chain = kind.First().Flat ? new JointChain(body, solver._angles, joints.SkipLast(1).ToList(), joints[^1].C0.Position, samples, still) : new JointChain(body, solver._angles, joints, end, samples, still);
                foreach (var pull in kind) pull.Chain = chain;
            }
        }
    }

    public static Vector3 TravelBetween(Xf start, Xf end) => (end.Position - start.Position) with { Y = 0 } is var way && way.Length() > 1e-3f ? way : Vector3.Zero;

    public static IEnumerable<string> FindProblems(Rig body, Anatomy anatomy, double length, double? floor, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches,
        IReadOnlyList<Turn> turns, IReadOnlyList<ObjectHold> objects, bool loops = false)
    {
        var problems = FindCarryProblems(body, anatomy, planted, reaches).ToList();
        var tracks = ObjectTrack.AllOf(body, anatomy, objects, length, loops, floor, (_, _) => Xf.Identity);
        void Times(string which, double from, double to)
        {
            if (loops && (from < 0 || from >= length || from >= to || to - from > length + 1e-6)) problems.Add($"{which} must begin inside the loop and last one round at most, with \"from\" before \"to\".");
            else if (!loops && (from < 0 || to > length + 1e-6 || from >= to)) problems.Add($"{which} must lie inside the length, with \"from\" before \"to\".");
        }

        void Common(string which, string pointName, string? other, double[]? place, int? joints, double? blend)
        {
            if (place is { Length: not 3 }) problems.Add($"{which}: \"place\" needs three numbers, right, up, forward.");
            if (blend is < 0 or > LongestBlend) problems.Add(Say($"{which}: \"blend\" must be from 0 to {LongestBlend} seconds."));
            foreach (var name in new[] { pointName, other })
                if (name is not null && anatomy.Find(name) is null) problems.Add($"{which} names \"{name}\". There is: {string.Join(", ", KnownNames(body, anatomy))}.");
            if (anatomy.Find(pointName) is not { } point) return;
            var most = anatomy.UpFrom(point.Part).Count;
            if (most == 0) problems.Add($"{which}: no joint moves {pointName}.");
            else if (joints is { } wanted && (wanted < 1 || wanted > most)) problems.Add($"{which}: \"joints\" must be from 1 to {most}.");
        }

        if (planted.Count > 0 && floor is null) problems.Add("\"planted\" needs \"floor\", the height it stands on.");
        foreach (var stand in planted)
        {
            var which = Say($"The planted {stand.Part} from {stand.From} to {stand.To}");
            if (!anatomy.Ends.Contains(stand.Part)) problems.Add($"\"planted\" names \"{stand.Part}\". It works for the ends of limbs: {string.Join(", ", anatomy.Ends)}.");
            Times(which, stand.From, stand.To);
            if (stand.Place is { Length: not 2 }) problems.Add($"{which}: \"place\" needs two numbers, right and forward.");
        }
        foreach (var reach in reaches)
        {
            var which = Say($"The reach of {reach.Point} from {reach.From} to {reach.To}");
            Times(which, reach.From, reach.To);
            Common(which, reach.Point, reach.On, reach.Place, reach.Joints, reach.Blend);
            problems.AddRange(FindObjectProblems(tracks, anatomy, which, reach.Point, reach.On, reach.From, reach.To));
            if (reach.Path is null && reach.Ease != Ease.Smooth) problems.Add($"{which}: \"ease\" needs a \"path\".");
            if (reach.Path is null) continue;
            if (reach.Place is not null) problems.Add($"{which} may have only one of \"place\" and \"path\".");
            if (PlacePath.Problem(reach.Path, reach.From, reach.To, reach.Ease) is { } wrong) problems.Add($"{which}: {wrong}");
        }
        foreach (var turn in turns)
        {
            var which = Say($"The turn of {turn.Point} from {turn.From} to {turn.To}");
            Times(which, turn.From, turn.To);
            Common(which, turn.Point, turn.Other, turn.Place, turn.Joints, turn.Blend);
            problems.AddRange(FindObjectProblems(tracks, anatomy, which, turn.Point, turn.Other, turn.From, turn.To));
            if (new[] { turn.Looks, turn.Like is not null, turn.Against is not null, turn.Way is not null }.Count(said => said) > 1)
                problems.Add($"{which} may have only one of \"on\" or \"place\", \"like\", \"against\" and \"way\".");
            if (turn.Way is { } way && (way.Length != 3 || way.All(n => Math.Abs(n) < 1e-6))) problems.Add($"{which}: \"way\" needs three numbers, right, up, forward, not all 0.");
        }
        return problems.Count > 0 ? problems : FindConflicts(body, anatomy, length, floor, planted, reaches, turns, objects, loops);
    }

    public static IEnumerable<string> FindConflicts(Rig body, Anatomy anatomy, double length, double? floor, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches,
        IReadOnlyList<Turn> turns, IReadOnlyList<ObjectHold> objects, bool loops)
    {
        var problems = new List<string>();
        double Shown(double time) => Math.Round(loops && (time < 0 || time > length + 1e-6) ? time - Math.Floor(time / length) * length : time, 4);
        var solver = new InverseKinematics(body, anatomy, length, floor, planted, reaches, turns, objects, _ => [], loops);
        foreach (var pull in solver._pulls)
        {
            if (pull.On is { } on && solver.MovedWith(on, false).Contains(pull.Joints[0].Part))
                problems.Add(Say($"The {(pull.Turn is null ? "reach" : "turn")} of {pull.Name} from {Shown(pull.WrittenFrom)} cannot use {on.Name}, which moves together with it."));
            problems.AddRange(solver.FindChasing(pull));
            foreach (var other in solver._pulls.TakeWhile(p => p != pull).Where(pull.Shares))
            {
                var joint = pull.Joints.First(other.Joints.Contains).Part;
                if (pull.From < other.To - 1e-6)
                    problems.Add(pull.Kind == other.Kind && pull.Stand is not null ? Say($"{pull.Name} is planted twice at {Shown(pull.WrittenFrom)} s.")
                        : Say($"{other.Name} and {pull.Name} both move {joint} at {Shown(Math.Max(0, pull.From))} s."));
                else if (pull.Kind != other.Kind && !pull.TakesOver && pull.From - other.To < LeastGap - 1e-6)
                    problems.Add(Say($"{other.Name} lets go at {Shown(other.To)} s and {pull.Name} takes over {joint} at {Shown(pull.WrittenFrom)} s. Leave {LeastGap} s between them."));
            }
        }
        if (problems.Count == 0) solver.Sort(problems);
        return problems.Distinct().ToList();
    }

    private static IEnumerable<string> KnownNames(Rig body, Anatomy anatomy) =>
        anatomy.Points.Concat(body.ObjectPoints).Concat(body.Objects.Select(o => o.Point)).Select(p => p.Name).Concat(body.Joints.Select(j => j.Part));

    public IReadOnlyDictionary<string, Xf> Pose(double time) => Solve(time, _pulls.Count, null, null);

    public double MissingTurn(string name, double time)
    {
        var pose = Solve(time, _pulls.Count, null, null);
        return _pulls.Where(p => p.Turn is not null && p.Name == name && time >= p.From && time <= p.To).Select(p => MissedTurn(p, time, pose)).DefaultIfEmpty().Max();
    }

    public IReadOnlyList<TurnTarget> TurnTargets(double time)
    {
        var active = _pulls.Where(p => p.Turn is not null && time >= p.From && time <= p.To).ToList();
        if (active.Count == 0) return [];
        var pose = Solve(time, _pulls.Count, null, null);
        return active.Select(p => TargetOf(p, time, pose)).ToList();
    }

    public double Missing(string name, double time)
    {
        var missing = new Dictionary<string, double>();
        Solve(time, _pulls.Count, missing, null);
        return missing.GetValueOrDefault(name);
    }

    public IReadOnlyList<ReachTarget> Targets(double time)
    {
        var (missing, places) = (new Dictionary<string, double>(), new Dictionary<Pull, Vector3>());
        var pose = Solve(time, _pulls.Count, missing, places);
        return places.Where(p => p.Key.Reach is not null && time >= p.Key.From && time <= p.Key.To)
            .Select(p => new ReachTarget(p.Key.Name, p.Value, WorldOf(pose, p.Key.Part).Apply(p.Key.End), missing[p.Key.Name],
                p.Key.Path?.Shown.Select(place => Placed(p.Key.On, place, pose) + ShiftOf(p.Key, time)).ToList())).ToList();
    }

    private Dictionary<string, Xf> Solve(double time, int count, Dictionary<string, double>? missing, Dictionary<Pull, Vector3>? places, IReadOnlySet<Pull>? needed = null)
    {
        var pose = _raw(time);
        var turned = new HashSet<Pull>();
        foreach (var pull in _pulls.Take(count).Where(p => p.Found is null && (needed is null || needed.Contains(p))))
        {
            var amount = Weight(pull, time);
            if (amount <= 0) continue;
            var turn = pull.Turn is null ? _pulls.Take(count).Where(p => p.Turn is not null && p.Found is null && Together(p, pull) && Weight(p, time) > 0).OrderBy(p => p.TakesOver != pull.TakesOver).FirstOrDefault() : null;
            if (pull.Turn is not null)
            {
                if (!turned.Contains(pull)) TurnAlone(pull, time, pose, amount);
                continue;
            }
            Vector3 goal;
            var miss = turn is null ? ReachOnce(pull, time, pose, amount, out goal) : ReachAndTurn(pull, amount, turn, Weight(turn, time), time, pose, out goal);
            if (turn is not null) turned.Add(turn);
            if (places is not null) places[pull] = goal;
            if (missing is not null) missing[pull.Name] = Math.Max(miss, missing.GetValueOrDefault(pull.Name));
        }
        return pose;
    }

    private double ReachOnce(Pull pull, double time, Dictionary<string, Xf> pose, float amount, out Vector3 place)
    {
        var free = FreeOf(pull, pose);
        var goal = time < pull.From && CorrectionAtContact(pull) is { } correction
            ? new Xf(free.Position + correction.Position * amount, Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, correction.Rotation, amount) * free.Rotation))
            : Xf.Blend(free, GoalOf(pull, time, pose), amount);
        place = goal.Position;
        return Pulled(pull, pose, goal, Smooth(Math.Min(1, amount * 2)));
    }

    private Xf? CorrectionAtContact(Pull pull)
    {
        if (pull.Original is { } original) return CorrectionAtContact(original);
        if (pull.Correction is { } known) return known;
        if (pull.Stand is null || !_correcting.Add(pull)) return null;
        var pose = Solve(pull.From, _pulls.IndexOf(pull), null, null, NeededFor(pull));
        var (free, goal) = (FreeOf(pull, pose), GoalOf(pull, pull.From, pose));
        _correcting.Remove(pull);
        pull.Correction = new Xf(goal.Position - free.Position, Quaternion.Normalize(goal.Rotation * Quaternion.Conjugate(free.Rotation)));
        return pull.Correction;
    }

    private double Pulled(Pull pull, Dictionary<string, Xf> pose, Xf goal, float weight)
    {
        var hangsOn = WorldOf(pose, pull.Joints[0].Parent);
        if (!pull.Flat) return pull.Chain!.Reach(pose, hangsOn, goal.Position, weight, pull.Carries);
        var last = pull.Joints[^1];
        var written = pose.GetValueOrDefault(last.Part, Xf.Identity);
        var pivot = (goal * last.InverseC1.Inverse()).Position;
        var before = new Dictionary<string, Xf>(pose);
        var miss = pull.Chain!.Reach(pose, hangsOn, pivot, 1, pull.Carries);
        var above = WorldOf(pose, last.Parent) * last.C0;
        var turned = Quaternion.Normalize(Quaternion.Conjugate(above.Rotation) * goal.Rotation * Quaternion.Conjugate(last.InverseC1.Rotation));
        pose[last.Part] = Xf.Blend(written, written with { Rotation = turned }, weight);
        foreach (var joint in pull.Joints.SkipLast(1)) pose[joint.Part] = Xf.Blend(before.GetValueOrDefault(joint.Part, Xf.Identity), pose[joint.Part], weight);
        return miss;
    }

    private float Weight(Pull pull, double time)
    {
        var end = pull.After is { GoesOn: true } next ? next.From : pull.To;
        if (pull.Always || time >= pull.From && time <= end) return 1;
        var early = time < pull.From;
        if (early ? pull.GoesOn : end > pull.To) return 0;
        var neighbor = early ? pull.Before?.To : pull.After?.From;
        var room = early ? pull.From - (neighbor ?? (_loops ? double.NegativeInfinity : 0)) : (neighbor ?? (_loops ? double.PositiveInfinity : _length)) - pull.To;
        var blend = Math.Min(early ? pull.Blend : pull.Leave, neighbor is null ? room : room / 2);
        var away = early ? pull.From - time : time - pull.To;
        return blend <= 1e-6 || away >= blend ? 0 : Smooth(1 - away / blend);
    }

    private Xf FreeOf(Pull pull, Dictionary<string, Xf> pose)
    {
        var place = WorldOf(pose, pull.Part);
        return pull.Flat ? place : place with { Position = place.Apply(pull.End) };
    }

    private Xf GoalOf(Pull pull, double time, Dictionary<string, Xf> pose)
    {
        var goal = OwnGoal(pull, pose, time);
        if (!pull.GoesOn) return goal;
        var share = ShareOf(pull, time);
        return share >= 1 ? goal : Xf.Blend(OwnGoal(pull.Before!, pose, time), goal, Smooth(share));
    }

    private static double ShareOf(Pull pull, double time) => Math.Clamp((time - pull.From) / Math.Max(1e-6, Math.Min(pull.Blend, pull.To - pull.From)), 0, 1);

    private Xf OwnGoal(Pull pull, Dictionary<string, Xf> pose, double time)
    {
        if (pull.Spot.Adds) return FreeOf(pull, pose) is var free ? free with { Position = free.Position + (pull.Path is { } way ? way.At(LocalTime(pull, time)) : Placed(null, Shift(pull.Reach!.Place!), pose)) } : default;
        if (pull.Flat) return Standing(pull, FreeOf(pull, pose), AnchorOf(pull));
        if (pull.Path is { } path) return new Xf(Placed(pull.On, path.At(LocalTime(pull, time)), pose) + ShiftOf(pull, time), Quaternion.Identity);
        return new Xf(pull.On is null ? AnchorOf(pull).Place + pull.Spot.Along * (float)time : PlaceOf(pull.On, pull.Reach!.Place, pose), Quaternion.Identity);
    }

    private double PeriodOf(Pull pull) => pull.Spot.Every > 0 ? pull.Spot.Every : _length;

    private double RoundOf(Pull pull, double time) => pull.Always || pull.Spot.Every > 0 ? Math.Floor((time - pull.WrittenFrom) / PeriodOf(pull) + 1e-9) : pull.Round;

    private double LocalTime(Pull pull, double time) => time - RoundOf(pull, time) * PeriodOf(pull);

    private Vector3 TravelOf(Pull pull) => _travels.GetValueOrDefault(_body.WhoOf(pull.Part));

    private Vector3 ShiftOf(Pull pull, double time) => pull.On is not null ? Vector3.Zero : (pull.Spot.Every > 0 ? pull.Spot.Further : TravelOf(pull)) * (float)RoundOf(pull, time) + pull.Spot.Along * (float)time;

    private Vector3 PlaceOf(BodyPoint? on, double[]? place, Dictionary<string, Xf> pose) =>
        Placed(on, place is null ? Vector3.Zero : Shift(place), pose);

    private static Vector3 Shift(double[] place) => new((float)place[0], (float)place[1], (float)-place[2]);

    private Vector3 Placed(BodyPoint? on, Vector3 shift, Dictionary<string, Xf> pose) => on is null ? shift : WorldOf(pose, on.Part).Apply(on.Offset.Position + Vector3.Transform(shift, Quaternion.Conjugate(_rest[on.Part].Rotation)));

    private Xf Standing(Pull pull, Xf free, Anchor anchor)
    {
        var (toes, heading, _) = anchor;
        var lift = 0f;
        if (pull.Stand!.Toes)
        {
            var turned = Turned(pull.Part, free);
            heading = HeadingOf(turned);
            lift = Math.Clamp(-MathF.Asin(Math.Clamp(turned.Turn(-Vector3.UnitZ).Y, -1, 1)), 0, HighestHeel);
        }
        var turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, heading) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -lift));
        return new Xf(toes - Vector3.Transform(ToesOf(pull.Part), turn), Quaternion.Normalize(turn * _rest[pull.Part].Rotation));
    }

    private Anchor AnchorOf(Pull pull)
    {
        if (pull.Original is { } original) return AnchorOf(original) is var there ? there with { Place = there.Place + TravelOf(pull) * pull.Round } : default;
        if (pull.Anchor is { } known) return known;
        if (!_finding.Add(pull)) return FindAnchor(pull, _raw(pull.WrittenFrom), false);
        var anchor = FindAnchor(pull, null, pull.GoesOn);
        _finding.Remove(pull);
        pull.Anchor = anchor;
        return anchor;
    }

    private Anchor FindAnchor(Pull pull, Dictionary<string, Xf>? known, bool goesOn)
    {
        if (pull.Resting is { } there) return new Anchor(there.Position, 0, there.Rotation);
        Dictionary<string, Xf> Posed() => known ?? Solve(pull.WrittenFrom, _pulls.IndexOf(pull), null, null, NeededFor(pull));
        if (pull.Turn is not null) return new Anchor(default, 0, FindFacing(pull, Posed(), goesOn));
        if (pull.On is not null || pull.Path is not null) return default;
        var place = pull.Reach?.Place;
        if (place is not null) return new Anchor(new Vector3((float)place[0], (float)place[1], (float)-place[2]), 0);
        if (pull.Stand is { Place: null } && goesOn) return AnchorOf(pull.Before!);
        var pose = Posed();
        var along = pull.Spot.Along * (float)pull.WrittenFrom;
        if (goesOn && pull.Reach is not null) return new Anchor(OwnGoal(pull.Before!, pose, pull.WrittenFrom).Position - along, 0);
        var free = FreeOf(pull, pose);
        return pull.Reach is not null ? new Anchor(free.Position - along, 0) : StandingAt(pull, free);
    }

    private Anchor StandingAt(Pull pull, Xf free)
    {
        var center = pull.Stand!.Place is [var right, var forward] ? new Vector3((float)right, 0, (float)-forward) : free.Position;
        if (!pull.Flat) return new Anchor(center with { Y = _floor }, 0);
        var heading = HeadingOf(Turned(pull.Part, free));
        var toes = center + Vector3.Transform(ToesOf(pull.Part) with { Y = 0 }, Quaternion.CreateFromAxisAngle(Vector3.UnitY, heading));
        return new Anchor(toes with { Y = _floor }, heading);
    }

    private Xf Turned(string part, Xf place) => place with { Rotation = Quaternion.Normalize(place.Rotation * Quaternion.Conjugate(_rest[part].Rotation)) };

    private Vector3 ToesOf(string part)
    {
        var (low, high) = Bounds(part);
        return new Vector3((low.X + high.X) / 2, low.Y, low.Z);
    }

    private (Vector3 Low, Vector3 High) Bounds(string part)
    {
        var corners = Enumerable.Range(0, 8).Select(i => _rest[part].Turn(Box.Corner(_body.Parts[part], i))).ToList();
        return (corners.Aggregate(Vector3.Min), corners.Aggregate(Vector3.Max));
    }

    private static float HeadingOf(Xf turned)
    {
        var forward = turned.Turn(-Vector3.UnitZ);
        if (new Vector2(forward.X, forward.Z).Length() < 0.2f) forward = turned.Turn(forward.Y < 0 ? Vector3.UnitY : -Vector3.UnitY);
        return MathF.Atan2(-forward.X, -forward.Z);
    }

    private Pull PullOf(Planted stand)
    {
        var joints = JointsUpFrom(stand.Part, null);
        var (low, high) = Bounds(stand.Part);
        var size = high - low;
        var flat = joints.Count > 1 && size.Y <= MathF.Max(size.X, size.Z) * FlatShape;
        var contact = Vector3.Transform(new Vector3((low.X + high.X) / 2, low.Y, (low.Z + high.Z) / 2), Quaternion.Conjugate(_rest[stand.Part].Rotation));
        return new Pull
        {
            Name = stand.Part, Kind = $"planted {stand.Part}{InKind(stand.Spot)}", Spot = stand.Spot, From = stand.From, To = stand.To, Blend = UsualBlend, Joints = joints,
            Part = stand.Part, End = contact, Stand = stand, Flat = flat,
        };
    }

    private Pull PullOf(Reach reach)
    {
        var found = FoundFor(_anatomy.Find(reach.Point)!, reach.From, reach.To);
        var point = HeldBy(_anatomy.Find(reach.Point)!, reach.From, reach.To);
        return new Pull
        {
            Name = point.Name, Kind = $"reach {point.Name} {point.Part} {reach.Joints} {found?.Index}{InKind(reach.Spot)}", Spot = reach.Spot, Flat = reach.Spot.Adds && JointsUpFrom(point.Part, reach.Joints).Count > 1, Found = found, Moves = TrackOf(_tracks, _anatomy.Find(reach.Point)), From = reach.From, To = reach.To, Blend = reach.Blend ?? UsualBlend, Leaving = reach.Leaving,
            Joints = JointsUpFrom(point.Part, reach.Joints), Part = point.Part, End = point.Offset.Position, Reach = reach,
            On = reach.On is null ? null : Following(_anatomy.Find(reach.On)!, reach.From, reach.To, Touches(reach, _anatomy, _body) ? (point.Part, point.Offset.Position) : null, reach.Joins), Path = reach.Path is { } path ? new PlacePath(path, reach.From, reach.Spot.Every > 0 ? reach.From + reach.Spot.Every : reach.To, reach.Ease, reach.Spot.Every > 0 ? reach.Spot.Every : _loops ? _length : null) : null,
        };
    }

    private static string InKind(LayerSpot spot) => spot.Level == 0 ? "" : $" in layer {spot.Level}";

    private List<Joint> JointsUpFrom(string part, int? count)
    {
        var limb = _anatomy.LimbOf(part);
        var above = _anatomy.UpFrom(part);
        return (count is { } wanted ? above.Take(wanted) : above.TakeWhile(limb.Contains)).Reverse().Select(p => _joints[p]).ToList();
    }

    private void Sort(List<string> problems)
    {
        var sorted = new List<Pull>();
        var open = new List<Pull>();
        foreach (var pull in _pulls) Add(pull);
        _pulls.Clear();
        _pulls.AddRange(sorted);

        void Add(Pull pull)
        {
            if (sorted.Contains(pull)) return;
            if (open.Contains(pull))
            {
                if (open[^1].Turn is { Looks: true } && pull.Turn is not null && _body.WhoOf(open[^1].Part) != _body.WhoOf(pull.Part)) return;
                problems.Add(Say($"{open[^1].Name} and {pull.Name} wait for each other at {Math.Max(pull.WrittenFrom, open[^1].WrittenFrom)} s. Give one of them a \"place\"."));
                return;
            }
            open.Add(pull);
            foreach (var below in _pulls.Where(p => p.Spot.Level < pull.Spot.Level && p.Joints.Any(pull.Joints.Contains)).ToList()) Add(below);
            var causes = _pulls.Where(p => Together(p, pull) && pull.Turn is null && MeetsInTime(p, pull)).Append(pull).Where(p => p.On is not null).ToList();
            var needs = causes.Where(p => !p.Joins).SelectMany(p => MovedWith(p.On!, true)).Concat(_anatomy.UpFrom(pull.Joints[0].Parent)).ToHashSet();
            var joined = causes.Where(p => p.Joins).SelectMany(p => MovedWith(p.On!, false)).ToHashSet();
            foreach (var other in _pulls.Where(p => p != pull && (MeetsInTime(p, pull) && p.Joints.Any(j => needs.Contains(j.Part)) || MeetsInside(p, pull) && p.Joints.Any(j => joined.Contains(j.Part)))).ToList()) Add(other);
            open.Remove(pull);
            sorted.Add(pull);
        }
    }

    private static bool MeetsInside(Pull other, Pull pull) => other.From - other.Blend < pull.To - 1e-6 && pull.From < other.To + other.Leave - 1e-6;

    private static bool MeetsInTime(Pull a, Pull b) => a.From - a.Blend < b.To + b.Leave && b.From - b.Blend < a.To + a.Leave;

    private Xf WorldOf(Dictionary<string, Xf> pose, string part) => !_joints.TryGetValue(part, out var joint) ? _followed.TryGetValue(part, out var followed) ? PlaceOf(followed, pose) : _body.PlaceOfRoot(part)
        : WorldOf(pose, joint.Parent) * joint.C0 * pose.GetValueOrDefault(part, Xf.Identity) * joint.InverseC1;

    private static float Smooth(double share) => (float)(share * share * (3 - 2 * share));

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
