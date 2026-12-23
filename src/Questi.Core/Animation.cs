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

public sealed record PartPose(double Bend = 0, double Side = 0, double Twist = 0, double[]? Move = null);

public sealed record KeyPose(
    double At, string? Name = null, string? Like = null, bool Mirror = false, Ease Ease = Ease.Smooth,
    IReadOnlyDictionary<string, PartPose>? Parts = null);

public sealed record Animation(
    double Length, IReadOnlyList<KeyPose> Poses, double? Floor = null,
    IReadOnlyList<Stretch>? Stretches = null, IReadOnlyDictionary<string, double>? Delays = null,
    string? By = null, string? Changes = null, DateTime? Saved = null, IReadOnlyList<Planted>? Planted = null)
{
    private const int MostPoses = 400;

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

    public Take Play(string title, Rig body)
    {
        var problems = FindProblems(body);
        if (problems.Count > 0) throw new ProjectProblem("The animation has mistakes:\n" + string.Join("\n", problems.Take(12).Select(p => "  " + p)));
        var angles = new BodyAngles(body);
        var tracks = Tracks().Select(t => (Part: t.Key, Track: t.Value, Delay: Delays?.GetValueOrDefault(t.Key) ?? 0)).ToList();
        Dictionary<string, Xf> Free(double time)
        {
            var pose = new Dictionary<string, Xf>(tracks.Count);
            foreach (var (part, track, delay) in tracks)
            {
                var v = track.At(time - Math.Min(delay, Math.Max(0, Length - time)));
                pose[part] = new Xf(new Vector3((float)v[3], (float)v[4], (float)-v[5]), angles.Turn(part, new PartAngles(v[0], v[1], v[2])));
            }
            return pose;
        }

        if (Planted is not { Count: > 0 } planted) return new Take(title, body, Length, (float?)Floor, Stretches ?? [], Free);
        var planting = new Planting(body, Length, (float)Floor!.Value, planted, Free);
        return new Take(title, body, Length, (float?)Floor, Stretches ?? [], planting.Pose) { Planted = planted, Missing = planting.Missing };
    }

    public Animation WithLength(double length)
    {
        var scale = length / Length;
        double Scaled(double time) => Math.Min(Math.Round(time * scale, 4), length);
        return this with
        {
            Length = length,
            Poses = Poses.Select(p => p with { At = Scaled(p.At) }).ToList(),
            Stretches = Stretches?.Select(s => s with { From = Scaled(s.From), To = Scaled(s.To) }).ToList(),
            Planted = Planted?.Select(p => p with { From = Scaled(p.From), To = Scaled(p.To) }).ToList(),
        };
    }

    public string Write()
    {
        var text = new StringBuilder("{\n");
        void Line(string name, object value) => text.Append($"  \"{name}\": {JsonSerializer.Serialize(value, Format)},\n");
        if (By is not null) Line("by", By);
        if (Changes is not null) Line("changes", Changes);
        if (Saved is not null) Line("saved", Saved);
        Line("length", Length);
        if (Floor is { } floor) Line("floor", floor);
        if (Stretches is { Count: > 0 })
            text.Append("  \"stretches\": [\n" + string.Join(",\n", Stretches.Select(s =>
                $"    {{ \"name\": {JsonSerializer.Serialize(s.Name, Format)}, \"from\": {Number(s.From)}, \"to\": {Number(s.To)} }}")) + "\n  ],\n");
        if (Planted is { Count: > 0 })
            text.Append("  \"planted\": [\n" + string.Join(",\n", Planted.Select(p =>
                $"    {{ \"part\": {JsonSerializer.Serialize(p.Part, Format)}, \"from\": {Number(p.From)}, \"to\": {Number(p.To)}"
                + (p.Place is { } place ? $", \"place\": [{string.Join(", ", place.Select(Number))}]" : "") + (p.Toes ? ", \"toes\": true" : "") + " }")) + "\n  ],\n");
        if (Delays is { Count: > 0 }) Line("delays", Delays);
        text.Append("  \"poses\": [\n" + string.Join(",\n", Poses.Select(WritePose)) + "\n  ]\n}\n");
        return text.ToString();
    }

    public static Animation From(Take take, double closeEnough = 2, int mostPoses = 40)
    {
        var angles = new BodyAngles(take.Body);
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
        return new Animation(Math.Round(take.Length, 4), poses, take.Floor is { } floor ? Math.Round(floor, 3) : null, take.Stretches);
    }

    private static PartPose ToPose(double[] row)
    {
        var move = row[3..].Select(v => Math.Round(v, 3) + 0.0).ToArray();
        return new PartPose(Math.Round(row[0], 1) + 0.0, Math.Round(row[1], 1) + 0.0, Math.Round(row[2], 1) + 0.0, move.Any(v => v != 0) ? move : null);
    }

    private Dictionary<string, Track> Tracks()
    {
        var full = new Dictionary<string, IReadOnlyDictionary<string, PartPose>>();
        var keys = new Dictionary<string, List<Key>>();
        foreach (var pose in Poses)
        {
            var parts = new Dictionary<string, PartPose>();
            if (pose.Like is not null)
                foreach (var (part, turn) in full[pose.Like])
                    parts[pose.Mirror ? Sides.Other(part) : part] = pose.Mirror ? Mirrored(part, turn) : turn;
            foreach (var (part, turn) in pose.Parts ?? new Dictionary<string, PartPose>()) parts[part] = turn;
            if (pose.Name is not null) full[pose.Name] = parts;
            foreach (var (part, turn) in parts)
            {
                if (!keys.TryGetValue(part, out var list)) keys[part] = list = [];
                list.Add(new Key(pose.At, pose.Ease, [turn.Bend, turn.Side, turn.Twist, .. turn.Move ?? [0, 0, 0]]));
            }
        }
        return keys.ToDictionary(k => k.Key, k => new Track(k.Value));
    }

    private static PartPose Mirrored(string part, PartPose turn)
    {
        var move = turn.Move is { } m ? new[] { -m[0], m[1], m[2] } : null;
        return Sides.Split(part) is null ? new PartPose(turn.Bend, -turn.Side, -turn.Twist, move) : turn with { Move = move };
    }

    private List<string> FindProblems(Rig body)
    {
        var problems = new List<string>();
        if (Length is not (>= MoveDescription.Shortest and <= MoveDescription.Longest))
            problems.Add(Say($"\"length\" is {Length}, it must be from {MoveDescription.Shortest} to {MoveDescription.Longest} seconds."));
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
        problems.AddRange(FindPlantingProblems(body));
        foreach (var stretch in Stretches ?? [])
            if (stretch.From < 0 || stretch.To > Length + 1e-6 || stretch.From >= stretch.To) problems.Add($"The stretch \"{stretch.Name}\" must lie inside the length, with \"from\" before \"to\".");
        return problems;
    }

    private IEnumerable<string> FindPlantingProblems(Rig body)
    {
        if (Planted is not { Count: > 0 } planted) yield break;
        if (Floor is null) yield return "\"planted\" needs \"floor\", the height the feet stand on.";
        var feet = Planting.FeetOf(body);
        foreach (var stand in planted)
        {
            var which = Say($"The planted {stand.Part} from {stand.From} to {stand.To}");
            if (!feet.Contains(stand.Part)) yield return $"\"planted\" names \"{stand.Part}\". It works for: {(feet.Count == 0 ? "nothing on this body" : string.Join(", ", feet))}.";
            if (stand.From < 0 || stand.To > Length + 1e-6 || stand.From >= stand.To) yield return $"{which} must lie inside the length, with \"from\" before \"to\".";
            if (stand.Place is { Length: not 2 }) yield return $"{which}: \"place\" needs two numbers, right and forward.";
        }
        foreach (var foot in planted.GroupBy(p => p.Part).Select(g => g.OrderBy(p => p.From).ToList()))
            for (var i = 1; i < foot.Count; i++)
                if (foot[i].From < foot[i - 1].To - 1e-6) yield return Say($"{foot[i].Part} is planted twice at {foot[i].From} s.");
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
        if (part.Bend != 0) said.Add($"\"bend\": {Number(part.Bend)}");
        if (part.Side != 0) said.Add($"\"side\": {Number(part.Side)}");
        if (part.Twist != 0) said.Add($"\"twist\": {Number(part.Twist)}");
        if (part.Move is { } move) said.Add($"\"move\": [{string.Join(", ", move.Select(Number))}]");
        return said.Count == 0 ? "{}" : $"{{ {string.Join(", ", said)} }}";
    }

    private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private sealed record Key(double At, Ease Ease, double[] Values);

    private sealed class Track(List<Key> keys)
    {
        private readonly SmoothCurve? _smooth = keys.Count > 1 ? new SmoothCurve(keys.Select(k => new[] { k.At }.Concat(k.Values).ToArray()).ToList()) : null;

        public double[] At(double time)
        {
            if (_smooth is null || time <= keys[0].At) return keys[0].Values;
            if (time >= keys[^1].At) return keys[^1].Values;
            var next = 1;
            while (keys[next].At < time) next++;
            var (from, to) = (keys[next - 1], keys[next]);
            if (to.Ease == Ease.Smooth) return _smooth.At(time);
            var u = (time - from.At) / (to.At - from.At);
            u = to.Ease switch { Ease.Accelerate => u * u, Ease.Decelerate => 1 - (1 - u) * (1 - u), _ => u };
            return from.Values.Zip(to.Values, (a, b) => a + (b - a) * u).ToArray();
        }
    }
}
