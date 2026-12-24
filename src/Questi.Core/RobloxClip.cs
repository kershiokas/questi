using System.Numerics;

namespace Questi.Core;

public enum PoseEasing
{
    Linear,
    Constant,
    Elastic,
    ReversedCubic,
    Bounce,
    Cubic,
}

public enum PoseDirection
{
    In,
    Out,
    InOut,
}

public sealed record ClipKey(double Time, Xf Place, PoseEasing Easing, PoseDirection Direction);

public sealed record RobloxClip(
    string Name, double Length, IReadOnlyDictionary<string, IReadOnlyList<ClipKey>> Tracks,
    IReadOnlyList<Stretch> Stretches, IReadOnlyList<string> LostMarkers)
{
    public static readonly IReadOnlyList<string> Endings = [".rbxm", ".rbxmx"];

    private const string UnnamedSequence = "KeyframeSequence";
    private const int LongestName = 60;
    private const double LengthOfOnePose = 1;

    public IEnumerable<string> Parts => Tracks.Keys;

    public static IReadOnlyList<RobloxClip> Read(string path)
    {
        var file = Path.GetFileName(path);
        if (!Endings.Contains(Path.GetExtension(path).ToLowerInvariant())) throw new ProjectProblem($"Only {string.Join(" and ", Endings)} files can be imported.");
        if (!File.Exists(path)) throw new ProjectProblem($"There is no file {path}.");
        try
        {
            var everything = RobloxFile.Read(path).SelectMany(i => i.Everything).ToList();
            var clips = everything.Where(i => i.Kind == "KeyframeSequence").Select(s => Read(s, Path.GetFileNameWithoutExtension(path))).OfType<RobloxClip>().ToList();
            if (clips.FirstOrDefault(c => c.Length > MoveDescription.Longest) is { } tooLong) throw new ProjectProblem($"{tooLong.Name} is longer than {MoveDescription.Longest} s.");
            if (clips.Count > 0) return clips;
            throw new ProjectProblem(everything.Any(i => i.Kind == "CurveAnimation")
                ? $"{file} holds a CurveAnimation. Only a KeyframeSequence can be read so far."
                : everything.Any(i => i.Kind == "Animation")
                ? $"{file} only links to an uploaded animation. Save the KeyframeSequence instead."
                : $"{file} has no animation. It contains: {string.Join(", ", RobloxFile.Read(path).Take(4).Select(i => $"{i.Name} ({i.Kind})"))}.");
        }
        catch (InvalidDataException problem)
        {
            throw new ProjectProblem($"{file} cannot be read. {problem.Message}");
        }
    }

    public Take Play(string title, Rig body)
    {
        var tracks = body.Joints.Where(j => Tracks.ContainsKey(j.Part))
            .Select(j => (j.Part, Keys: Tracks[j.Part].Select(k => k with { Place = j.FromOwnFrame(k.Place) }).ToList())).ToList();
        return Take.Empty(title, body, Length) with { Stretches = Stretches, Pose = time => tracks.ToDictionary(t => t.Part, t => At(t.Keys, time)) };
    }

    public string LeftOutOn(Rig body)
    {
        var parts = Parts.Where(p => body.Joints.All(j => j.Part != p)).ToList();
        return string.Join(" ", new[]
        {
            parts.Count > 0 ? $"Parts left out: {string.Join(", ", parts)}." : "",
            LostMarkers.Count > 0 ? $"Markers left out: {string.Join(", ", LostMarkers)}." : "",
        }.Where(t => t.Length > 0));
    }

    public static double Progress(PoseEasing easing, PoseDirection direction, double time) => easing switch
    {
        PoseEasing.Constant => time > 0 && time >= direction switch { PoseDirection.In => 0, PoseDirection.Out => 1, _ => 0.5 } ? 1 : 0,
        PoseEasing.Elastic => Elastic(direction, time),
        PoseEasing.Bounce when direction == PoseDirection.InOut => time < 0.5 ? Bounce(2 * time) / 2 : (1 + Bounce(2 * time - 1)) / 2,
        PoseEasing.Bounce => Directed(Bounce, direction, time),
        PoseEasing.Cubic => Directed(Cube, direction, time),
        PoseEasing.ReversedCubic => Directed(Cube, direction switch { PoseDirection.In => PoseDirection.Out, PoseDirection.Out => PoseDirection.In, _ => direction }, time),
        _ => time,
    };

    private static RobloxClip? Read(RobloxItem sequence, string fileName)
    {
        var tracks = new Dictionary<string, List<ClipKey>>();
        var markers = new List<(string Name, string Value, double Time)>();
        var last = 0.0;
        foreach (var (frame, time) in sequence.Children.Where(c => c.Kind == "Keyframe").Select(f => (f, TimeOf(f))).OrderBy(f => f.Item2))
        {
            last = time;
            markers.AddRange(frame.Children.Where(c => c.Kind == "KeyframeMarker").Select(m => (m.Name, m.Values.GetValueOrDefault("Value") as string ?? "", time)));
            foreach (var pose in frame.Everything.Where(i => i.Kind == "Pose" && i.Name != RobloxRig.Root && (i.Get<float>("Weight") ?? 1) > 0))
            {
                if (!tracks.TryGetValue(pose.Name, out var keys)) tracks[pose.Name] = keys = [];
                if (keys.Count > 0 && keys[^1].Time == time) continue;
                keys.Add(new ClipKey(time, pose.Get<Xf>("CFrame") ?? Xf.Identity, (PoseEasing)(pose.Get<int>("EasingStyle") ?? 0), (PoseDirection)(pose.Get<int>("EasingDirection") ?? 0)));
            }
        }
        if (tracks.Count == 0) return null;
        var (stretches, lost) = Pair(markers);
        return new RobloxClip(NameOf(sequence, fileName), last == 0 ? LengthOfOnePose : Math.Max(last, MoveDescription.Shortest),
            tracks.ToDictionary(t => t.Key, IReadOnlyList<ClipKey> (t) => t.Value), stretches, lost);
    }

    private static double TimeOf(RobloxItem frame) => Math.Round(Math.Max(0, frame.Get<float>("Time") ?? 0), 5);

    private static string NameOf(RobloxItem sequence, string fileName)
    {
        var name = sequence.Name.Trim();
        if (name == UnnamedSequence || Project.FolderNameFor(name).Length == 0) name = fileName;
        return name.Length > LongestName ? name[..LongestName].Trim() : name;
    }

    private static (List<Stretch> Stretches, List<string> Lost) Pair(List<(string Name, string Value, double Time)> markers)
    {
        var (stretches, lost) = (new List<Stretch>(), new List<string>());
        var open = new Dictionary<string, double>();
        foreach (var (name, value, time) in markers.OrderBy(m => m.Time).ThenBy(m => m.Value))
        {
            if (value == "start" && open.TryAdd(name, time)) continue;
            if (value == "end" && open.Remove(name, out var from) && from < time) stretches.Add(new Stretch(name, from, time));
            else lost.Add(name);
        }
        return (stretches.OrderBy(s => s.From).ToList(), lost.Concat(open.Keys).Distinct().ToList());
    }

    private static Xf At(List<ClipKey> keys, double time)
    {
        var next = keys.FindIndex(k => k.Time > time);
        if (next == 0) return keys[0].Place;
        if (next < 0) return keys[^1].Place;
        var (from, to) = (keys[next - 1], keys[next]);
        return Xf.Blend(from.Place, to.Place, (float)Progress(from.Easing, from.Direction, (time - from.Time) / (to.Time - from.Time)));
    }

    private static double Directed(Func<double, double> curve, PoseDirection direction, double time) => direction switch
    {
        PoseDirection.In => curve(time),
        PoseDirection.Out => 1 - curve(1 - time),
        _ => time < 0.5 ? curve(2 * time) / 2 : 1 - curve(2 - 2 * time) / 2,
    };

    private static double Cube(double time) => time * time * time;

    private static double Bounce(double time) => 1 - Landing(1 - time);

    private static double Landing(double time)
    {
        const double strength = 7.5625;
        const double width = 2.75;
        var (middle, height) = (time * width) switch
        {
            < 1 => (0, 0),
            < 2 => (1.5, 0.75),
            < 2.5 => (2.25, 0.9375),
            _ => (2.625, 0.984375),
        };
        var away = time - middle / width;
        return strength * away * away + height;
    }

    private static double Elastic(PoseDirection direction, double time)
    {
        if (time is <= 0 or >= 1) return time;
        static double Swing(double at, double period) => Math.Pow(2, -10 * at) * Math.Sin((at - period / 4) * 2 * Math.PI / period);
        return direction switch
        {
            PoseDirection.In => -Swing(1 - time, 0.3),
            PoseDirection.Out => 1 + Swing(time, 0.3),
            _ when time < 0.5 => -0.5 * Math.Pow(2, 10 * (2 * time - 1)) * Math.Sin((2 * time - 1 - 0.1125) * 2 * Math.PI / 0.45),
            _ => 1 + 0.5 * Swing(2 * time - 1, 0.45),
        };
    }
}
