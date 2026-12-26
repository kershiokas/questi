using System.Numerics;

namespace Questi.Core;

public sealed record BodyPose(string On, IReadOnlyDictionary<string, PartPose> Parts)
{
    public bool Fits(Rig body)
    {
        var known = body.Joints.Select(j => j.Part).ToHashSet();
        return known.Contains(On) && Parts.Keys.All(known.Contains);
    }

    public BodyPose? For(string part, Anatomy anatomy) => part == On ? this
        : anatomy.TwinOf(On) == part ? new BodyPose(part, Parts.ToDictionary(p => anatomy.TwinOf(p.Key) ?? p.Key, p => p.Value)) : null;

    public IReadOnlyList<string> Places(Anatomy anatomy) => anatomy.TwinOf(On) is { } twin ? [On, twin] : [On];

    public bool IsLike(BodyPose other) => On == other.On && Parts.Count == other.Parts.Count
        && Parts.All(p => other.Parts.TryGetValue(p.Key, out var there) && (p.Value.Bend, p.Value.Side, p.Value.Twist) == (there.Bend, there.Side, there.Twist));

    public static BodyPose From(Rig body, IReadOnlyList<string> chosen, IReadOnlyDictionary<string, Xf> pose)
    {
        var anatomy = new Anatomy(body);
        if (chosen.Count == 0) throw new ProjectProblem("Choose a part first.");
        var below = anatomy.PartsFrom(chosen).ToHashSet();
        var all = body.Joints.Select(j => j.Part).Where(below.Contains).ToList();
        var saved = chosen.Count == 1 && all.Count > 1 ? all.Where(p => p != chosen[0]).ToList() : all;
        var on = body.Joints.Select(j => j.Part).First(chosen.Contains);
        var angles = new BodyAngles(body with { HasUprightAngles = false });
        return new BodyPose(on, saved.ToDictionary(p => p, p =>
        {
            var (bend, side, twist) = angles.Read(p, pose.GetValueOrDefault(p, Xf.Identity).Rotation);
            return new PartPose(Math.Round(bend, 1) + 0.0, Math.Round(side, 1) + 0.0, Math.Round(twist, 1) + 0.0);
        }));
    }
}

public sealed record ReadyPoses(string Body, IReadOnlyDictionary<string, BodyPose> Poses, IReadOnlyDictionary<string, double>? Lengths = null)
{
    private const string Ending = ".poses";
    private const int LongestName = 40;

    public static ReadyPoses Load(string path) => ProjectFiles.Read<ReadyPoses>(path);

    public static string PathFor(string bodyFile) => Path.ChangeExtension(bodyFile, Ending);

    public static IReadOnlyDictionary<string, BodyPose> ReadOwn(string bodyFile) =>
        File.Exists(PathFor(bodyFile)) ? ProjectFiles.Read<Dictionary<string, BodyPose>>(PathFor(bodyFile)) : new Dictionary<string, BodyPose>();

    public static IReadOnlyDictionary<string, BodyPose> For(Rig body, IReadOnlyList<ReadyPoses> ready)
    {
        var all = new Dictionary<string, BodyPose>(StringComparer.OrdinalIgnoreCase);
        var meant = ready.FirstOrDefault(r => r.Body == body.Name) ?? ready.Where(r => r.Poses.Count > 0 && r.Poses.Values.All(p => p.Fits(body))).MinBy(r => r.DifferenceTo(body));
        foreach (var (name, pose) in meant?.Poses ?? new Dictionary<string, BodyPose>())
            if (pose.Fits(body)) all[name] = pose;
        if (body.Source is { } file)
            foreach (var (name, pose) in ReadOwn(file))
                if (pose.Fits(body)) all[name] = pose;
        return all;
    }

    public static IReadOnlyDictionary<string, double> LengthsOf(Rig body, IEnumerable<string> parts)
    {
        var anatomy = new Anatomy(body);
        var joints = body.Joints.ToDictionary(j => j.Part);
        var lengths = parts.Distinct().Where(p => joints.ContainsKey(p) && joints.ContainsKey(joints[p].Parent))
            .ToDictionary(p => p, p => (double)Vector3.Distance(anatomy.PivotOf(p), anatomy.PivotOf(joints[p].Parent)));
        var sum = Math.Max(1e-9, lengths.Values.Sum());
        return lengths.ToDictionary(l => l.Key, l => Math.Round(l.Value / sum, 4));
    }

    private double DifferenceTo(Rig body) => Lengths is not { Count: > 0 } ? 1 : LengthsOf(body, Lengths.Keys) is var there ? Lengths.Sum(l => Math.Abs(l.Value - there.GetValueOrDefault(l.Key))) : 1;

    public static void Add(Rig body, string name, BodyPose pose) => Change(body, own =>
    {
        name = name.Trim();
        if (name.Length is 0 or > LongestName) throw new ProjectProblem($"The pose needs a name of 1 to {LongestName} letters.");
        if (body.Poses.ContainsKey(name) || own.Keys.Any(k => k.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new ProjectProblem($"There is already a pose called \"{name}\".");
        own[name] = pose;
    });

    public static void Remove(Rig body, string name) => Change(body, own =>
    {
        if (!own.Remove(name)) throw new ProjectProblem($"\"{name}\" came with Questi and stays.");
    });

    private static void Change(Rig body, Action<Dictionary<string, BodyPose>> change)
    {
        var file = body.Source ?? throw new ProjectProblem($"{body.Name} has no file.");
        ProjectFiles.Alone(PathFor(file), () =>
        {
            var own = new Dictionary<string, BodyPose>(ReadOwn(file));
            change(own);
            ProjectFiles.Write(PathFor(file), own);
            return true;
        });
    }
}
