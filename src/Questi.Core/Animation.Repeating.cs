using System.Numerics;

namespace Questi.Core;

public sealed record Repeat(string Limb, string On, double Later = 0)
{
    public string InWords => FormattableString.Invariant($"{On} does what {Limb} does{(Later > 0 ? $", {Later:0.###} s later" : "")}");
}

public sealed partial record Animation
{
    private sealed record Follower(IReadOnlyDictionary<string, string> Parts, bool Flipped, double Later, Vector3 From, Vector3 To, Xf FromPlace, Xf ToPlace)
    {
        private float Side => Flipped ? -1 : 1;

        public double[] Values(double[] v) => Flipped ? [v[0], v[1], v[2], -v[3], v[4], v[5]] : v;

        private bool InOneFrame => FromPlace == Xf.Identity && ToPlace == Xf.Identity;

        public double[] Way(double[] way)
        {
            if (InOneFrame) return [way[0] * Side + 0.0, way[1], way[2]];
            var own = Vector3.Transform(new Vector3((float)way[0], (float)way[1], (float)-way[2]), Quaternion.Conjugate(FromPlace.Rotation));
            var there = ToPlace.Turn(own with { X = own.X * Side });
            return [there.X, there.Y, -there.Z];
        }

        public double[] Place(double[] place, Vector3 travelled)
        {
            if (InOneFrame) return Moved(place, travelled);
            var own = FromPlace.Inverse().Apply(new Vector3((float)place[0], (float)place[1], (float)-place[2]));
            var moved = Moved([own.X, own.Y, -own.Z], Vector3.Zero);
            var there = ToPlace.Apply(new Vector3((float)moved[0], (float)moved[1], (float)-moved[2])) + travelled;
            return [there.X, there.Y, -there.Z, .. place[3..]];
        }

        private double[] Moved(double[] place, Vector3 travelled) =>
        [
            To.X + (place[0] - From.X) * Side + travelled.X, place[1] + To.Y - From.Y + travelled.Y, place[2] - To.Z + From.Z - travelled.Z, .. place[3..],
        ];
    }

    private sealed record Held(IReadOnlyList<Planted> Planted, IReadOnlyList<Reach> Reach, IReadOnlyList<Turn> Turn);

    private IReadOnlyList<Repeat> Repeats => Repeat ?? [];

    private List<Follower> Followers(Anatomy anatomy) => Repeats.Select(r =>
    {
        var (from, to) = (anatomy.StartOf(r.Limb)!, anatomy.StartOf(r.On)!);
        return new Follower(anatomy.Matching(from, to)!, anatomy.IsLeft(from) != anatomy.IsLeft(to), r.Later, anatomy.PivotOf(from), anatomy.PivotOf(to), anatomy.PlaceOf(from), anatomy.PlaceOf(to));
    }).ToList();

    private Held AllHeld(Anatomy anatomy, Func<string, Vector3> travel)
    {
        var (planted, reaches, turns) = (new List<Planted>(Planted ?? []), new List<Reach>(Reach ?? []), new List<Turn>(Turn ?? []));
        foreach (var follower in Followers(anatomy))
        {
            foreach (var stand in Planted ?? [])
                if (follower.Parts.TryGetValue(stand.Part, out var part) && Later(stand.From) is { } moved)
                {
                    var place = stand.Place is { } p ? follower.Place([p[0], 0, p[1]], moved.Travelled) : null;
                    planted.Add(stand with { Part = part, From = stand.From + moved.By, To = stand.To + moved.By, Place = place is null ? null : [place[0], place[2]] });
                }
            foreach (var reach in Reach ?? [])
                if (reach.On is null && Counterpart(anatomy, follower, reach.Point) is { } point && Later(reach.From) is { } moved)
                    reaches.Add(reach.Moved(t => t + moved.By) with
                    {
                        Point = point, Place = reach.Place is { } place ? follower.Place(place, moved.Travelled) : null,
                        Path = reach.Path?.Select(p => follower.Place(p.Length == 4 ? [p[0], p[1], p[2], p[3] + moved.By] : p, moved.Travelled)).ToArray(),
                    });
            foreach (var turn in Turn ?? [])
                if (turn.Other is null && Counterpart(anatomy, follower, turn.Point) is { } point && Later(turn.From) is { } moved)
                    turns.Add(turn with
                    {
                        Point = point, From = turn.From + moved.By, To = turn.To + moved.By, Way = turn.Way is { } way ? follower.Way(way) : null,
                        Place = turn.Place is { } place ? follower.Place(place, moved.Travelled) : null,
                    });

            (double By, Vector3 Travelled)? Later(double from)
            {
                if (!Loop) return from + follower.Later < Length - 1e-6 ? (follower.Later, Vector3.Zero) : null;
                var rounds = Math.Floor((from + follower.Later) / Length + 1e-9);
                return (follower.Later - rounds * Length, travel(follower.Parts.Values.First()) * (float)(follower.Later / Length - rounds));
            }
        }
        return new Held(planted, reaches, turns);
    }

    private static string? Counterpart(Anatomy anatomy, Follower follower, string name) =>
        anatomy.Points.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } point
            ? follower.Parts.TryGetValue(point.Part, out var on) ? anatomy.OppositeOf(point) is { } other && other.Part == on ? other.Name : null : null
            : follower.Parts.GetValueOrDefault(name);

    private Held InsideTheLength(Held held)
    {
        IEnumerable<(double From, double To)> Inside(double from, double to) => to <= Length + 1e-6 ? [(from, Math.Min(to, Length))]
            : !Loop ? [(from, Length)] : to - from >= Length - 1e-6 ? [(0, Length)] : [(from, Length), (0, to - Length)];
        return new Held(
            held.Planted.SelectMany(p => Inside(p.From, p.To).Select(i => p with { From = i.From, To = i.To })).ToList(),
            held.Reach.SelectMany(r => Inside(r.From, r.To).Select(i => r with { From = i.From, To = i.To })).ToList(),
            held.Turn.SelectMany(t => Inside(t.From, t.To).Select(i => t with { From = i.From, To = i.To })).ToList());
    }

    private Animation Unlinked(Rig body)
    {
        var anatomy = new Anatomy(body);
        var own = Tracks(anatomy);
        var followers = Followers(anatomy);
        var sources = followers.SelectMany(f => f.Parts.Where(p => own.ContainsKey(p.Key)).Select(p => (Part: p.Value, Of: p.Key, Follower: f))).ToDictionary(p => p.Part);
        double[] Wanted(string part, double time) => sources.TryGetValue(part, out var s) ? s.Follower.Values(own[s.Of].At(time - s.Follower.Later)) : own[part].At(time);

        var held = AllHeld(anatomy, TravelOf(body, FreePose(new BodyAngles(WithOwnAngles(body)))));
        var delays = new Dictionary<string, double>(Delays ?? new Dictionary<string, double>());
        foreach (var (part, of, _) in sources.Values)
            if (delays.TryGetValue(of, out var delay)) delays.TryAdd(part, delay);
        var animation = this with { Repeat = null, Planted = held.Planted, Reach = held.Reach, Turn = held.Turn, Delays = delays };
        foreach (var (part, of, follower) in sources.Values)
        {
            var times = own[of].Times.Select(t => t + follower.Later).Select(t => !Loop ? Math.Min(t, Length) : t > Length ? t - Length : t);
            if (Loop && own[of].GoesFurther) times = times.Append(0).Append(Length);
            foreach (var time in times.Select(t => Math.Round(t, 4)).Distinct().Order()) animation = animation.WithKeys(time, [part], Wanted, anatomy);
        }
        return animation.FollowClosely(Wanted, anatomy);
    }

    private bool KeepsRepeats(Tuning tuning, Anatomy anatomy)
    {
        var whole = tuning.From <= 1e-6 && tuning.To >= Length - 1e-6;
        var linked = Followers(anatomy).SelectMany(f => f.Parts).SelectMany(p => new[] { p.Key, p.Value }).ToHashSet();
        return tuning.Hold == 0 && (tuning.Speed == 1 || whole) && (tuning.Strength == 1 || (tuning.Parts is { } parts ? !parts.Any(linked.Contains) : whole));
    }

    private IEnumerable<string> FindRepeatProblems(Anatomy anatomy)
    {
        var problems = new List<string>();
        var (written, taken) = (new HashSet<string>(), new Dictionary<string, string>());
        foreach (var repeat in Repeats)
        {
            var which = $"The repeat of {repeat.Limb} on {repeat.On}";
            var unknown = new[] { repeat.Limb, repeat.On }.FirstOrDefault(n => anatomy.StartOf(n) is null);
            if (unknown is not null)
            {
                problems.Add($"\"repeat\" names \"{unknown}\". Name the first part of a limb: {string.Join(", ", anatomy.Chains.Select(c => c.Parts[0]))}.");
                continue;
            }
            if (repeat.Later < 0 || repeat.Later >= Length) problems.Add(Say($"{which}: \"later\" must be from 0 to less than the length of {Length} s."));
            if (anatomy.Matching(anatomy.StartOf(repeat.Limb)!, anatomy.StartOf(repeat.On)!) is not { } parts)
            {
                problems.Add($"{which} does not work, they are not two separate limbs with the same joints.");
                continue;
            }
            written.UnionWith(parts.Keys);
            foreach (var part in parts.Values)
                if (!taken.TryAdd(part, repeat.On)) problems.Add($"{which}: {part} repeats another limb already.");
            foreach (var name in (Reach ?? []).Where(r => r.On is null).Select(r => r.Point).Concat((Turn ?? []).Where(t => t.Other is null).Select(t => t.Point)).Distinct())
                if (anatomy.Points.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } point && parts.TryGetValue(point.Part, out var there)
                    && anatomy.OppositeOf(point)?.Part != there) problems.Add($"{which}: {there} has no point like \"{name}\". Use the part {point.Part} instead.");
        }
        if (taken.Keys.FirstOrDefault(written.Contains) is { } both) problems.Add($"{both} is repeated and repeats another limb. Repeat the limb that has the poses.");
        foreach (var (pose, parts) in Poses.Zip(FullPoses(Poses, anatomy)))
            if (parts.Keys.FirstOrDefault(taken.ContainsKey) is { } part)
                problems.Add(Say($"{taken[part]} repeats another limb, so the pose at {pose.At} cannot move {part} too.{(pose.Mirror ? " \"mirror\" copies the limb to it." : "")}"));
        return problems;
    }

    private Func<string, Vector3> TravelOf(Rig body, Func<double, Dictionary<string, Xf>> pose) => part =>
    {
        if (!Loop || body.CarrierOf(body.WhoOf(part)) is not { } carrier) return Vector3.Zero;
        return InverseKinematics.TravelBetween(body.Solve(pose(0))[carrier.Part], body.Solve(pose(Length))[carrier.Part]);
    };
}
