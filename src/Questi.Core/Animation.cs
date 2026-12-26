using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Questi.Core;

public enum Ease
{
    Smooth,
    Linear,
    Accelerate,
    Decelerate,
}

public sealed record PartPose(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Bend = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Side = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Twist = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double[]? Move = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Pose = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double? Amount = null);

public sealed record KeyPose(
    double At, string? Name = null, string? Like = null, bool Mirror = false, Ease Ease = Ease.Smooth,
    IReadOnlyDictionary<string, PartPose>? Parts = null);

public sealed partial record Animation(
    double Length, IReadOnlyList<KeyPose> Poses, double? Floor = null,
    IReadOnlyList<Stretch>? Stretches = null, IReadOnlyDictionary<string, double>? Delays = null,
    string? By = null, string? Changes = null, DateTime? Saved = null, IReadOnlyList<Planted>? Planted = null,
    IReadOnlyList<Reach>? Reach = null, IReadOnlyList<Turn>? Turn = null, IReadOnlyList<Flight>? Flight = null,
    bool Loop = false, IReadOnlyList<Repeat>? Repeat = null, IReadOnlyList<ObjectHold>? Objects = null,
    IReadOnlyList<Carried>? Carried = null)
{
    private const int MostPoses = 400;
    private const string AlongTheLimb = "limb";

    public string? Angles { get; init; }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, WrittenLimit>>? Limits { get; init; }

    [JsonPropertyName("travel")]
    public double[]? Travels { get; init; }

    [JsonIgnore]
    public bool IsSaved { get; init; }

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) },
    };

    public static Animation Read(string path) => Parse(File.ReadAllText(path), Path.GetFileName(path));

    public static Animation Parse(string text, string name)
    {
        try
        {
            return JsonSerializer.Deserialize<Animation>(text, Format) ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException problem)
        {
            throw new ProjectProblem($"{name} cannot be read. {problem.Message}");
        }
    }

    private sealed record Ready(Rig Body, Rig AsPlaced, BodyAngles Angles, Held Held, Func<double, Dictionary<string, Xf>> Pose, IReadOnlyList<FlightArc> Arcs, IReadOnlyList<CarryStart> Starts);

    private IEnumerable<double> MomentsWritten => Poses.SelectMany(p => Repeats.Select(r => p.At + r.Later).Prepend(p.At));

    private Ready Prepare(Rig body)
    {
        body = WithOwnLimits(WithOwnAngles(body.AsPlaced ?? body));
        var asPlaced = body;
        var problems = FindProblems(body);
        if (problems.Count > 0) throw new ProjectProblem("The animation has mistakes:\n" + string.Join("\n", problems.Take(12).Select(p => "  " + p)));
        var angles = new BodyAngles(body);
        var free = FreePose(angles);
        body = WithGrips(body, angles.Anatomy);
        if (Objects is { Count: > 0 }) angles = new BodyAngles(body);
        var held = WithTaking(AllHeld(angles.Anatomy, TravelOf(body, free)), body, angles.Anatomy);
        var (planted, reaches, turns) = (held.Planted, held.Reach, held.Turn);
        var rides = Carried is { Count: > 0 };
        var carrying = rides ? null : InverseKinematics.CarryingOf(body, angles.Anatomy, Length, Floor, planted, reaches, Objects ?? [], free, Loop);
        var flights = rides ? null : new Flights(body, Flight ?? [], carrying is null ? free : carrying.Pose);
        (Func<double, Dictionary<string, Xf>> Pose, IReadOnlyList<FlightArc> Arcs, IReadOnlyList<CarryStart> Starts) together = rides ? TakenAlong(body, angles.Anatomy, held, free) : (flights!.Pose, flights.Arcs, carrying?.Starts ?? []);
        return new Ready(body, asPlaced, angles, held, together.Pose, together.Arcs, together.Starts);
    }

    public Take Play(string title, Rig body)
    {
        if (HasNamedPoses) return Opened(body).Play(title, body);
        return PlayReady(title, body) with { Written = this };
    }

    private Take PlayReady(string title, Rig given)
    {
        var (body, asPlaced, angles, held, pose, arcs, starts) = Prepare(given);
        var (planted, reaches, turns) = (held.Planted, held.Reach, held.Turn);
        var shown = InsideTheLength(held);
        if (planted.Count + reaches.Count + turns.Count == 0) return WithObjects(new Take(title, body, Length, (float?)Floor, Stretches ?? [], pose) { Flights = arcs, Carried = Carried ?? [], Loops = Loop, Travels = Travels is not null, Repeats = Repeats, WrittenMoments = MomentsPerPart(angles.Anatomy, shown) }, angles.Anatomy, asPlaced);
        var solver = InverseKinematics.Of(body, angles.Anatomy, Length, Floor, planted, reaches, turns, Objects ?? [], MomentsWritten, pose, Loop);
        return WithObjects(new Take(title, body, Length, (float?)Floor, Stretches ?? [], solver.Pose)
        {
            Planted = shown.Planted, Reaches = shown.Reach, Missing = solver.Missing, Targets = solver.Targets,
            Turns = shown.Turn, MissingTurn = solver.MissingTurn, TurnTargets = solver.TurnTargets, Flights = arcs, Carried = Carried ?? [], Loops = Loop, Travels = Travels is not null, Repeats = Repeats, WrittenMoments = MomentsPerPart(angles.Anatomy, shown),
            CarryStarts = starts,
        }, angles.Anatomy, asPlaced, solver);
    }

    private (Func<double, Dictionary<string, Xf>> Pose, IReadOnlyList<FlightArc> Arcs, IReadOnlyList<CarryStart> Starts) TakenAlong(Rig body, Anatomy anatomy, Held held, Func<double, Dictionary<string, Xf>> free)
    {
        var (pose, arcs, starts) = (free, new List<FlightArc>(), new List<CarryStart>());
        var done = new HashSet<string>();
        bool IsOf(string? name, Func<string, bool> who) => name is null || anatomy.Find(name) is { } point && who(body.WhoOf(point.Part));
        foreach (var who in Ride.Order(body, anatomy, Carried!))
        {
            if (Carried!.Where(c => (c.Who ?? "") == who).ToList() is { Count: > 0 } own)
            {
                var others = held with
                {
                    Planted = held.Planted.Where(p => done.Contains(body.WhoOf(p.Part))).ToList(),
                    Reach = held.Reach.Where(r => IsOf(r.Point, done.Contains) && IsOf(r.On, done.Contains)).ToList(),
                    Turn = held.Turn.Where(t => IsOf(t.Point, done.Contains) && IsOf(t.Other, done.Contains)).ToList(),
                };
                var before = pose;
                Func<double, IReadOnlyDictionary<string, Xf>> carrier = others.Planted.Count + others.Reach.Count + others.Turn.Count == 0 ? before
                    : InverseKinematics.Of(body, anatomy, Length, Floor, others.Planted, others.Reach, others.Turn, [], Poses.Select(p => p.At), before, Loop).Pose;
                pose = new Ride(body, anatomy, who, own, before, (time, part) => body.Solve(carrier(time))[part]).Pose;
            }
            var (planted, reaches) = (held.Planted.Where(p => body.WhoOf(p.Part) == who).ToList(), held.Reach.Where(r => IsOf(r.Point, w => w == who)).ToList());
            if (InverseKinematics.CarryingOf(body, anatomy, Length, Floor, planted, reaches, [], pose, Loop) is { } carrying)
            {
                pose = carrying.Pose;
                starts.AddRange(carrying.Starts);
            }
            if ((Flight ?? []).Where(f => (f.Who ?? "") == who).ToList() is { Count: > 0 } jumps)
            {
                var flights = new Flights(body, jumps, pose);
                pose = flights.Pose;
                arcs.AddRange(flights.Arcs);
            }
            done.Add(who);
        }
        return (pose, arcs, starts);
    }

    private Dictionary<string, IReadOnlyList<double>> MomentsPerPart(Anatomy anatomy, Held held)
    {
        var moments = new Dictionary<string, IReadOnlyList<double>>();
        double Inside(double time) => Loop && time > Length ? time - Length : time;
        IEnumerable<double> Of(Track track, double later, double delay) =>
            track.Times.Select(t => Inside(t + later + delay)).Concat(!Loop && delay > 0 ? [Length - delay] : Array.Empty<double>());
        double DelayOf(string part) => Delays?.GetValueOrDefault(part) ?? 0;
        var own = Tracks(anatomy);
        foreach (var (part, track) in own) moments[part] = Of(track, 0, DelayOf(part)).ToList();
        foreach (var follower in Followers(anatomy))
            foreach (var (from, to) in follower.Parts.Where(p => own.ContainsKey(p.Key)))
                moments[to] = Of(own[from], follower.Later, Delays?.ContainsKey(to) == true ? DelayOf(to) : DelayOf(from)).ToList();
        var carried = held.Planted.Where(p => p.Carries).SelectMany(p => new[] { p.From, p.To }).Concat(held.Reach.Where(r => r.Carries).SelectMany(r => new[] { r.From, r.To })).ToList();
        if (carried.Count > 0)
            foreach (var part in held.Planted.Where(p => p.Carries).Select(p => p.Part).Concat(held.Reach.Where(r => r.Carries).Select(r => anatomy.Find(r.Point)!.Part)).SelectMany(anatomy.CarriersFor).Distinct()) moments[part] = moments.GetValueOrDefault(part, []).Concat(carried).ToList();
        foreach (var ride in Carried ?? [])
        {
            var causes = anatomy.UpFrom(anatomy.Find(ride.On)!.Part).SelectMany(p => moments.GetValueOrDefault(p, [])).Append(ride.From).Append(ride.To).Append(ride.From - (ride.Blend ?? InverseKinematics.UsualBlend)).Append(ride.To + (ride.Blend ?? InverseKinematics.UsualBlend)).ToList();
            foreach (var part in anatomy.CarriersOf(ride.Who ?? "")) moments[part] = moments.GetValueOrDefault(part, []).Concat(causes).ToList();
        }
        var written = new Dictionary<string, IReadOnlyList<double>>(moments);
        var flights = (Flight ?? []).SelectMany(f => new[] { f.From, f.To }).Concat((Objects ?? []).SelectMany(o => new[] { o.From, o.From + ObjectTrack.Settling, o.From + ObjectTrack.Sliding })).ToList();
        foreach (var stand in held.Planted) Add(stand.Part, null, null, [stand.From, stand.To]);
        foreach (var reach in held.Reach) Add(anatomy.Find(reach.Point)!.Part, reach.Joints, reach.On, [reach.From, reach.To, .. (reach.Path ?? []).Where(p => p.Length == 4).Select(p => Inside(p[3]))]);
        foreach (var turn in held.Turn) Add(anatomy.Find(turn.Point)!.Part, turn.Joints ?? 1, turn.Other, [turn.From, turn.To]);
        return moments;

        void Add(string part, int? joints, string? on, double[] times)
        {
            var above = anatomy.UpFrom(part);
            var limb = anatomy.LimbOf(part);
            var causes = above.Concat(on is null ? [] : anatomy.UpFrom(anatomy.Find(on)!.Part)).Distinct().SelectMany(p => written.GetValueOrDefault(p, [])).Concat(times).Concat(flights).ToList();
            foreach (var moved in joints is { } count ? above.Take(count) : above.Where(limb.Contains)) moments[moved] = moments.GetValueOrDefault(moved, []).Concat(causes).Distinct().ToList();
        }
    }

    private List<(string Part, Func<double, double[]> At)> Curves(Anatomy anatomy)
    {
        double DelayOf(string part) => Delays?.GetValueOrDefault(part) ?? 0;
        var own = Tracks(anatomy);
        var tracks = own.Select(t => (Part: t.Key, At: (Func<double, double[]>)(time => t.Value.At(time - (Loop ? DelayOf(t.Key) : Math.Min(DelayOf(t.Key), Math.Max(0, Length - time))))))).ToList();
        foreach (var follower in Followers(anatomy))
            foreach (var (from, to) in follower.Parts.Where(p => own.ContainsKey(p.Key)))
            {
                var (track, late) = (own[from], follower.Later + (Delays?.ContainsKey(to) == true ? DelayOf(to) : DelayOf(from)));
                tracks.Add((to, time => follower.Values(track.At(time - late))));
            }
        return tracks;
    }

    private Func<double, Dictionary<string, Xf>> FreePose(BodyAngles angles)
    {
        var tracks = Curves(angles.Anatomy);
        return time =>
        {
            var pose = new Dictionary<string, Xf>(tracks.Count);
            foreach (var (part, at) in tracks)
            {
                var v = at(time);
                pose[part] = new Xf(new Vector3((float)v[3], (float)v[4], (float)-v[5]), angles.Turn(part, new PartAngles(v[0], v[1], v[2])));
            }
            return Travels is not [var right, var forward] ? pose
                : angles.Body.Everyone.Aggregate(pose, (moved, m) => angles.Body.Shifted(moved, new Vector3((float)right, 0, (float)-forward) * (float)(time / Length), m.Name));
        };
    }

    private Rig WithOwnAngles(Rig body) => body with { HasUprightAngles = Angles is null };

    private Rig WithOwnLimits(Rig body) => body with { LimitsAtSaving = !IsSaved ? null : BodiesIn(body).ToDictionary(b => b.Name,
        b => Limits is null ? b.LimitsOfOldVersions : Limits.TryGetValue(b.Name, out var written) ? JointLimits.Of(b, written) : JointLimits.None) };

    private static IEnumerable<Rig> BodiesIn(Rig body) => body.Everyone.Select(m => m.Body).DistinctBy(b => b.Name);

    public Animation AsNew() => this with { By = null, Changes = null, Saved = null, Limits = null, UsedPoses = null, IsSaved = false };

    public Animation WithLimitsOf(Rig body) => IsSaved ? this : this with
    {
        Limits = (Planted?.Count ?? 0) + (Reach?.Count ?? 0) + (Turn?.Count ?? 0) + (Objects?.Count ?? 0) == 0 ? null : BodiesIn(body).ToDictionary(b => b.Name, b => b.Limits.Write(b)),
    };

    public Animation MarkedAlongTheLimb() => this with { Angles = AlongTheLimb };

    public Animation AlongLimbs(Rig body)
    {
        if (Angles is not null) return this;
        var (before, now) = (new BodyAngles(WithOwnAngles(body)), new BodyAngles(body with { HasUprightAngles = false }));
        var last = new Dictionary<string, double>();
        return MarkedAlongTheLimb() with { Poses = Poses.Select(p => p with { Parts = p.Parts?.ToDictionary(t => t.Key, t => Converted(t.Key, t.Value)) }).ToList() };

        PartPose Converted(string part, PartPose pose)
        {
            var angles = now.From(before, part, new PartAngles(pose.Bend, pose.Side, pose.Twist));
            if (angles.Twist != pose.Twist && last.TryGetValue(part, out var twist)) angles = angles with { Twist = angles.Twist + 360 * Math.Round((twist - angles.Twist) / 360) };
            last[part] = angles.Twist;
            return pose with { Bend = Math.Round(angles.Bend, 2) + 0.0, Side = Math.Round(angles.Side, 2) + 0.0, Twist = Math.Round(angles.Twist, 2) + 0.0 };
        }
    }

    public Animation WithLength(double length, double gravity = ProjectDescription.UsualGravity)
    {
        var scale = length / Length;
        double Scaled(double time) => time <= Length ? Math.Min(Math.Round(time * scale, 4), length) : Math.Round(time * scale, 4);
        return this with
        {
            Length = length,
            Poses = Poses.Select(p => p with { At = Scaled(p.At) }).ToList(),
            Stretches = Stretches?.Select(s => s with { From = Scaled(s.From), To = Scaled(s.To) }).ToList(),
            Planted = Planted?.Select(p => p with { From = Scaled(p.From), To = Scaled(p.To) }).ToList(),
            Reach = Reach?.Select(r => r.Moved(Scaled)).ToList(),
            Turn = Turn?.Select(t => t with { From = Scaled(t.From), To = Scaled(t.To) }).ToList(),
            Flight = Flight?.Select(f => f.Moved(Scaled, gravity)).ToList(),
            Repeat = Repeat?.Select(r => r with { Later = Scaled(r.Later) }).ToList(),
            Carried = Carried?.Select(c => c.Moved(Scaled)).ToList(),
            Objects = MovedObjects(Scaled, (o, approach) => Math.Min(Scaled(approach), Scaled(o.From)), gravity),
        };
    }

    public string Write()
    {
        var text = new StringBuilder("{\n");
        void Line(string name, object value) => text.Append($"  \"{name}\": {JsonSerializer.Serialize(value, Format)},\n");
        if (By is not null) Line("by", By);
        if (Changes is not null) Line("changes", Changes);
        if (Saved is not null) Line("saved", Saved);
        if (Angles is not null) Line("angles", Angles);
        if (Limits is not null) Line("limits", Limits);
        if (UsedPoses is not null) Line("usedPoses", UsedPoses);
        Line("length", Length);
        if (Loop) Line("loop", Loop);
        if (Travels is not null) Line("travel", Travels);
        if (Floor is { } floor) Line("floor", floor);
        if (Stretches is { Count: > 0 })
            text.Append("  \"stretches\": [\n" + string.Join(",\n", Stretches.Select(s =>
                $"    {{ \"name\": {JsonSerializer.Serialize(s.Name, Format)}, \"from\": {Number(s.From)}, \"to\": {Number(s.To)} }}")) + "\n  ],\n");
        if (Planted is { Count: > 0 })
            text.Append("  \"planted\": [\n" + string.Join(",\n", Planted.Select(p =>
                $"    {{ \"part\": {JsonSerializer.Serialize(p.Part, Format)}, \"from\": {Number(p.From)}, \"to\": {Number(p.To)}"
                + (p.Place is { } place ? $", \"place\": [{string.Join(", ", place.Select(Number))}]" : "") + (p.Toes ? ", \"toes\": true" : "") + (p.Carries ? ", \"carries\": true" : "") + " }")) + "\n  ],\n");
        if (Flight is { Count: > 0 })
            text.Append("  \"flight\": [\n" + string.Join(",\n", Flight.Select(f =>
                $"    {{ \"from\": {Number(f.From)}, \"to\": {Number(f.To)}{(f.Height is { } height ? $", \"height\": {Number(height)}" : "")}{(f.Who is { } who ? $", \"who\": {JsonSerializer.Serialize(who, Format)}" : "")} }}")) + "\n  ],\n");
        if (Carried is { Count: > 0 })
            text.Append("  \"carried\": [\n" + string.Join(",\n", Carried.Select(c =>
                $"    {{ {(c.Who is { } who ? $"\"who\": {JsonSerializer.Serialize(who, Format)}, " : "")}\"on\": {JsonSerializer.Serialize(c.On, Format)}, \"from\": {Number(c.From)}, \"to\": {Number(c.To)}"
                + (c.Place is { } place ? $", \"place\": [{string.Join(", ", place.Select(Number))}]" : "") + (c.Blend is { } blend ? $", \"blend\": {Number(blend)}" : "") + " }")) + "\n  ],\n");
        if (Reach is { Count: > 0 }) text.Append("  \"reach\": [\n" + string.Join(",\n", Reach.Select(r => $"    {WriteReach(r)}")) + "\n  ],\n");
        if (Turn is { Count: > 0 }) text.Append("  \"turn\": [\n" + string.Join(",\n", Turn.Select(t => $"    {WriteTurn(t)}")) + "\n  ],\n");
        if (Objects is { Count: > 0 }) text.Append("  \"objects\": [\n" + string.Join(",\n", Objects.Select(o => $"    {WriteObject(o)}")) + "\n  ],\n");
        if (Delays is { Count: > 0 }) Line("delays", Delays);
        if (Repeat is { Count: > 0 })
            text.Append("  \"repeat\": [\n" + string.Join(",\n", Repeat.Select(r =>
                $"    {{ \"limb\": {JsonSerializer.Serialize(r.Limb, Format)}, \"on\": {JsonSerializer.Serialize(r.On, Format)}{(r.Later != 0 ? $", \"later\": {Number(r.Later)}" : "")} }}")) + "\n  ],\n");
        text.Append("  \"poses\": [\n" + string.Join(",\n", Poses.Select(WritePose)) + "\n  ]\n}\n");
        return text.ToString();
    }

    public static Animation From(Take take, double closeEnough = 2, int mostPoses = 40)
    {
        var angles = new BodyAngles(take.Body with { HasUprightAngles = false });
        var times = take.Times(120);
        var original = times.Select(take.Pose).ToList();
        var parts = take.Body.Joints.Select(j => j.Part).ToList();
        var tables = parts.ToDictionary(p => p, p => Table(angles, p, original));
        var used = new SortedSet<int> { 0, times.Count - 1 };
        while (true)
        {
            var draft = Build(take, times, used, tables);
            var played = draft.Play(take.Title, take.Body);
            var (worst, at) = (0.0, -1);
            for (var i = 0; i < times.Count; i++)
            {
                if (used.Contains(i)) continue;
                var pose = played.Pose(times[i]);
                foreach (var part in parts)
                {
                    var (now, was) = (pose.GetValueOrDefault(part, Xf.Identity), original[i].GetValueOrDefault(part, Xf.Identity));
                    var off = Math.Max(now.DegreesTo(was), (now.Position - was.Position).Length() * 40);
                    if (off > worst) (worst, at) = (off, i);
                }
            }
            if (worst <= closeEnough || at < 0 || used.Count >= mostPoses) return draft;
            used.Add(at);
        }
    }

    private static double[][] Table(BodyAngles angles, string part, List<IReadOnlyDictionary<string, Xf>> poses)
    {
        var rows = new double[poses.Count][];
        for (var i = 0; i < poses.Count; i++)
        {
            var place = poses[i].GetValueOrDefault(part, Xf.Identity);
            var (bend, side, twist) = angles.Read(part, place.Rotation);
            if (i > 0) twist += 360 * Math.Round((rows[i - 1][2] - twist) / 360);
            rows[i] = [bend, side, twist, place.Position.X, place.Position.Y, -place.Position.Z];
        }
        return rows;
    }

    private static Animation Build(Take take, IReadOnlyList<double> times, SortedSet<int> used, Dictionary<string, double[][]> tables)
    {
        var moving = tables.Where(t => t.Value.Any(r => r.Any(v => Math.Abs(v) > 0.02))).ToList();
        var poses = used.Select((index, n) => new KeyPose(Math.Round(times[index], 4), n == 0 ? "start" : null, Parts: moving
            .Where(t => n == 0 || t.Value.Any(r => r.Zip(t.Value[0]).Any(v => Math.Abs(v.First - v.Second) > 0.02)))
            .ToDictionary(t => t.Key, t => ToPose(t.Value[index])))).ToList();
        return new Animation(Math.Round(take.Length, 4), poses, take.Floor is { } floor ? Math.Round(floor, 3) : null, take.Stretches, Loop: take.Loops).MarkedAlongTheLimb();
    }

    private static PartPose ToPose(double[] row)
    {
        var move = row[3..].Select(v => Math.Round(v, 3) + 0.0).ToArray();
        return new PartPose(Math.Round(row[0], 1) + 0.0, Math.Round(row[1], 1) + 0.0, Math.Round(row[2], 1) + 0.0, move.Any(v => v != 0) ? move : null);
    }

    private Dictionary<string, Track> Tracks(Anatomy anatomy)
    {
        var keys = new Dictionary<string, List<Key>>();
        foreach (var (pose, parts) in Poses.Zip(FullPoses(Poses, anatomy)))
            foreach (var (part, turn) in parts)
            {
                if (!keys.TryGetValue(part, out var list)) keys[part] = list = [];
                list.Add(new Key(pose.At, pose.Ease, [turn.Bend, turn.Side, turn.Twist, .. turn.Move ?? [0, 0, 0]]));
            }
        return keys.ToDictionary(k => k.Key, k => new Track(k.Value, Loop ? Length : null));
    }

    private static List<Dictionary<string, PartPose>> FullPoses(IReadOnlyList<KeyPose> poses, Anatomy anatomy)
    {
        var named = new Dictionary<string, IReadOnlyDictionary<string, PartPose>>();
        return poses.Select(pose =>
        {
            var parts = new Dictionary<string, PartPose>();
            if (pose.Like is not null)
                foreach (var (part, turn) in named[pose.Like])
                    parts[pose.Mirror ? anatomy.TwinOf(part) ?? part : part] = pose.Mirror ? Mirrored(turn, anatomy.TwinOf(part) is not null) : turn;
            foreach (var (part, turn) in pose.Parts ?? new Dictionary<string, PartPose>()) parts[part] = turn;
            if (pose.Name is not null) named[pose.Name] = parts;
            return parts;
        }).ToList();
    }

    private static PartPose Mirrored(PartPose turn, bool hasTwin)
    {
        var move = turn.Move is { } m ? new[] { -m[0], m[1], m[2] } : null;
        return hasTwin ? turn with { Move = move } : new PartPose(turn.Bend, -turn.Side, -turn.Twist, move);
    }

    private List<string> FindProblems(Rig body)
    {
        var problems = new List<string>();
        if (Length is not (>= MoveDescription.Shortest and <= MoveDescription.Longest))
            problems.Add(Say($"\"length\" is {Length}, it must be from {MoveDescription.Shortest} to {MoveDescription.Longest} seconds."));
        if (Angles is not (null or AlongTheLimb)) problems.Add($"\"angles\" is \"{Angles}\", it must be \"{AlongTheLimb}\" or left out.");
        if (Travels is not (null or [_, _]) || Travels?.All(double.IsFinite) == false) problems.Add("\"travel\" needs two numbers, [right, forward].");
        if (Poses.Count == 0) problems.Add("\"poses\" is empty, at least one pose is needed.");
        if (Poses.Count > MostPoses) problems.Add($"{Poses.Count} poses are too many, {MostPoses} is the most.");
        var known = body.Joints.Select(j => j.Part).ToHashSet();
        var names = new HashSet<string>();
        var before = double.NegativeInfinity;
        foreach (var pose in Poses)
        {
            var which = Say($"The pose at {pose.At}");
            if (pose.At < 0 || pose.At > Length + 1e-6) problems.Add(Say($"{which} is outside the length of {Length} s."));
            if (pose.At <= before) problems.Add($"{which} must come after the pose before it.");
            before = pose.At;
            if (pose.Like is not null && !names.Contains(pose.Like)) problems.Add($"{which} is like \"{pose.Like}\", but no earlier pose has that name.");
            if (pose.Like is null && pose.Mirror) problems.Add($"{which} has \"mirror\" without \"like\".");
            if (pose.Like is null && pose.Parts is not { Count: > 0 }) problems.Add($"{which} has neither \"parts\" nor \"like\".");
            if (pose.Name is not null && !names.Add(pose.Name)) problems.Add($"Two poses are called \"{pose.Name}\".");
            foreach (var (part, turn) in pose.Parts ?? new Dictionary<string, PartPose>())
            {
                if (!known.Contains(part)) problems.Add($"{which} names the part \"{part}\". The body has: {string.Join(", ", known)}.");
                if (turn.Move is { Length: not 3 }) problems.Add($"{which}, {part}: \"move\" needs three numbers, right, up, forward.");
            }
        }
        foreach (var (part, delay) in Delays ?? new Dictionary<string, double>())
        {
            if (!known.Contains(part)) problems.Add($"\"delays\" names the part \"{part}\", which the body does not have.");
            if (delay is < 0 or > 0.5) problems.Add($"The delay of {part} must be from 0 to 0.5 seconds.");
        }
        problems.AddRange(ObjectTrack.FindProblems(body, Objects ?? [], Length));
        if (problems.Count > 0 && Objects is { Count: > 0 }) return problems;
        var anatomy = new Anatomy(body);
        body = WithGrips(body, anatomy);
        if (Objects is { Count: > 0 }) anatomy = new Anatomy(body);
        var own = WithTaking(new Held(Planted ?? [], Reach ?? [], Turn ?? []), body, anatomy);
        problems.AddRange(Flights.FindProblems(body, Length, Flight ?? [], StandingIn(InsideTheLength(new Held(Planted ?? [], Reach ?? [], [])), body, anatomy)));
        if (Carried is { Count: > 0 }) problems.AddRange(Ride.FindProblems(body, anatomy, Length, Carried, StandingIn(own, body, anatomy), Flight ?? []));
        if (own.Planted.Count + own.Reach.Count + own.Turn.Count > 0)
            problems.AddRange(InverseKinematics.FindProblems(body, anatomy, Length, Floor, own.Planted, own.Reach, own.Turn, Objects ?? [], Loop));
        if (problems.Count == 0 && Repeats.Count > 0) problems.AddRange(FindRepeatProblems(anatomy));
        if (problems.Count == 0 && Repeats.Count > 0)
        {
            var held = WithTaking(AllHeld(anatomy, _ => Vector3.Zero), body, anatomy);
            problems.AddRange(Flights.FindProblems(body, Length, Flight ?? [], StandingIn(InsideTheLength(held), body, anatomy)));
            problems.AddRange(InverseKinematics.FindConflicts(body, anatomy, Length, Floor, held.Planted, held.Reach, held.Turn, Objects ?? [], Loop));
        }
        foreach (var stretch in Stretches ?? [])
            if (stretch.From < 0 || stretch.To > Length + 1e-6 || stretch.From >= stretch.To) problems.Add($"The stretch \"{stretch.Name}\" must lie inside the length, with \"from\" before \"to\".");
        return problems;
    }

    private static List<HeldEnd> StandingIn(Held held, Rig body, Anatomy anatomy) => held.Planted.Select(p => new HeldEnd($"{p.Part} is planted", p.From, p.To, body.WhoOf(p.Part)))
        .Concat(held.Reach.Where(r => r.Carries).Select(r => new HeldEnd($"{r.Point} carries the body", r.From, r.To, body.WhoOf(anatomy.Find(r.Point)?.Part ?? "")))).ToList();

    private static string WriteReach(Reach reach)
    {
        var said = new List<string>
        {
            $"\"point\": {JsonSerializer.Serialize(reach.Point, Format)}", $"\"from\": {Number(reach.From)}", $"\"to\": {Number(reach.To)}",
        };
        if (reach.On is not null) said.Add($"\"on\": {JsonSerializer.Serialize(reach.On, Format)}");
        if (reach.Place is { } place) said.Add($"\"place\": [{string.Join(", ", place.Select(Number))}]");
        if (reach.Path is { } path) said.Add($"\"path\": [{string.Join(", ", path.Select(p => $"[{string.Join(", ", p.Select(Number))}]"))}]");
        if (reach.Ease != Ease.Smooth) said.Add($"\"ease\": {JsonSerializer.Serialize(reach.Ease, Format)}");
        if (reach.Joints is { } joints) said.Add($"\"joints\": {joints}");
        if (reach.Blend is { } blend) said.Add($"\"blend\": {Number(blend)}");
        if (reach.Carries) said.Add("\"carries\": true");
        return $"{{ {string.Join(", ", said)} }}";
    }

    private static string WriteTurn(Turn turn)
    {
        var said = new List<string>
        {
            $"\"point\": {JsonSerializer.Serialize(turn.Point, Format)}", $"\"from\": {Number(turn.From)}", $"\"to\": {Number(turn.To)}",
        };
        foreach (var (word, name) in new[] { ("on", turn.On), ("like", turn.Like), ("against", turn.Against) })
            if (name is not null) said.Add($"\"{word}\": {JsonSerializer.Serialize(name, Format)}");
        foreach (var (word, numbers) in new[] { ("place", turn.Place), ("way", turn.Way) })
            if (numbers is not null) said.Add($"\"{word}\": [{string.Join(", ", numbers.Select(Number))}]");
        if (turn.Joints is { } joints) said.Add($"\"joints\": {joints}");
        if (turn.Blend is { } blend) said.Add($"\"blend\": {Number(blend)}");
        return $"{{ {string.Join(", ", said)} }}";
    }

    private static string WritePose(KeyPose pose)
    {
        var head = new List<string> { $"\"at\": {Number(pose.At)}" };
        if (pose.Name is not null) head.Add($"\"name\": {JsonSerializer.Serialize(pose.Name, Format)}");
        if (pose.Like is not null) head.Add($"\"like\": {JsonSerializer.Serialize(pose.Like, Format)}");
        if (pose.Mirror) head.Add("\"mirror\": true");
        if (pose.Ease != Ease.Smooth) head.Add($"\"ease\": {JsonSerializer.Serialize(pose.Ease, Format)}");
        if (pose.Parts is not { Count: > 0 }) return $"    {{ {string.Join(", ", head)} }}";
        return $"    {{ {string.Join(", ", head)}, \"parts\": {{\n"
            + string.Join(",\n", pose.Parts.Select(p => $"      \"{p.Key}\": {WritePart(p.Value)}")) + "\n    } }";
    }

    private static string WritePart(PartPose part)
    {
        var said = new List<string>();
        if (part.Pose is { } pose) said.Add($"\"pose\": {JsonSerializer.Serialize(pose, Format)}");
        if (part.Amount is { } amount) said.Add($"\"amount\": {Number(amount)}");
        if (part.Bend != 0) said.Add($"\"bend\": {Number(part.Bend)}");
        if (part.Side != 0) said.Add($"\"side\": {Number(part.Side)}");
        if (part.Twist != 0) said.Add($"\"twist\": {Number(part.Twist)}");
        if (part.Move is { } move) said.Add($"\"move\": [{string.Join(", ", move.Select(Number))}]");
        return said.Count == 0 ? "{}" : $"{{ {string.Join(", ", said)} }}";
    }

    private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private sealed record Key(double At, Ease Ease, double[] Values);

    private sealed class Track
    {
        private readonly List<Key> _written;
        private readonly List<Key> _keys;
        private readonly SmoothCurve? _smooth;
        private readonly double? _round;
        private readonly double[] _further;

        public Track(List<Key> keys, double? round)
        {
            (_written, _keys, _round) = (keys, round is { } length && keys.Count > 1 ? Repeated(keys, length) : keys, round);
            _further = round is { } whole && SmoothCurve.IsClosed(keys.Select(Row).ToList(), whole) ? keys[^1].Values.Zip(keys[0].Values, (a, b) => a - b).ToArray() : new double[keys[0].Values.Length];
            _smooth = _keys.Count > 1 ? new SmoothCurve(_keys.Select(Row).ToList()) : null;
        }

        public bool Moves => _written.Count > 1;

        public bool GoesFurther => _further.Any(v => v != 0);

        public IEnumerable<double> Times => _written.Select(k => k.At);

        public bool HasKeyNear(double time, double distance) => _written.Any(k => Math.Abs(k.At - time) <= distance);

        public (double From, double To) Around(double time)
        {
            if (_round is { } round) return (0, round);
            var next = _keys.FindIndex(k => k.At >= time - SamePose);
            return (_keys[Math.Max(0, next - 2)].At, _keys[Math.Min(_keys.Count - 1, next + 3)].At);
        }

        public double[] At(double time)
        {
            if (_round is { } round && (time < 0 || time > round))
            {
                var rounds = Math.Floor(time / round);
                return At(Math.Clamp(time - rounds * round, 0, round)).Zip(_further, (v, more) => v + rounds * more).ToArray();
            }
            if (_smooth is null || time <= _keys[0].At) return _keys[0].Values;
            if (time >= _keys[^1].At) return _keys[^1].Values;
            var next = 1;
            while (_keys[next].At < time) next++;
            var (from, to) = (_keys[next - 1], _keys[next]);
            if (to.Ease == Ease.Smooth) return _smooth.At(time);
            var u = (time - from.At) / (to.At - from.At);
            u = to.Ease switch { Ease.Accelerate => u * u, Ease.Decelerate => 1 - (1 - u) * (1 - u), _ => u };
            return from.Values.Zip(to.Values, (a, b) => a + (b - a) * u).ToArray();
        }

        private static double[] Row(Key key) => [key.At, .. key.Values];

        private static List<Key> Repeated(List<Key> keys, double length)
        {
            var rows = keys.Select(Row).ToList();
            var count = SmoothCurve.IsClosed(rows, length) ? keys.Count - 1 : keys.Count;
            var intoFirst = count < keys.Count ? keys[^1].Ease : keys[0].Ease;
            return SmoothCurve.Rounds(rows, length).Select((row, i) => new Key(row[0], i % count == 0 ? intoFirst : keys[i % count].Ease, row[1..])).ToList();
        }
    }
}
