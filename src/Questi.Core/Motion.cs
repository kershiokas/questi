using System.Numerics;

namespace Questi.Core;

public sealed record MotionKey(double Time, IReadOnlyDictionary<string, Xf> Parts);

public sealed record ObjectBone(string Name, string Limb, Xf Grip, Quaternion LimbAtRest)
{
    public Joint AsJoint => new(Name, Limb, Name, Grip, Xf.Identity);
}

public sealed record Motion(string Name, Rig Body, double Length, IReadOnlyList<MotionKey> Keys, IReadOnlyList<Stretch> Stretches, bool Loops)
{
    public Travel? Travel { get; init; }

    public Travel? JumpsBack { get; init; }

    public IReadOnlyList<string> LengthProblems { get; init; } = [];

    public IReadOnlySet<string>? Used { get; init; }

    public int Layer { get; init; } = Layering.Usual;

    public IReadOnlyList<ObjectBone> Objects { get; init; } = [];

    private const double CloseTurn = 0.5;
    private const double ClosePlace = 0.005;
    private const double CloseObject = 0.01;

    public static Motion Of(Take take, string name, bool loops = false, Take? whole = null)
    {
        whole ??= take;
        var rest = take.Body.Solve(new Dictionary<string, Xf>());
        bool IsOwn(string limb) => take.Shown is not { } member || whole.Body.WhoOf(limb) == member.Name;
        string Own(string limb) => take.Shown?.Own(limb) ?? limb;
        var tracks = whole.ObjectTracks.Where(t => IsOwn(t.Object.Limb) && (take.Used is not { } used || t.LimbsBetween(0, take.Length).Append(t.Object.Limb).Where(IsOwn).Select(Own).Any(used.Contains))).ToList();
        var bones = tracks.Select(t => new ObjectBone(t.Object.Name, Own(t.Object.Limb), t.Object.Offset, rest[Own(t.Object.Limb)].Rotation)).ToList();
        var parts = take.Body.Joints.Select(j => j.Part).Concat(bones.Select(b => b.Name)).ToList();
        var times = take.Times(Take.FrameRate).Concat(take.Stretches.SelectMany(s => new[] { s.From, s.To })).Concat(tracks.SelectMany(t => t.Switches()).Select(s => s.At)).Concat(tracks.SelectMany(t => t.Flights()).Select(f => f.To)).Where(t => t >= 0 && t <= take.Length)
            .Select(t => Math.Round(t, 5)).Distinct().Order().ToList();
        var poses = times.Select(t =>
        {
            var pose = new Dictionary<string, Xf>(take.Pose(t));
            var world = tracks.Count == 0 ? [] : whole.Place(t);
            foreach (var track in tracks) pose[track.Object.Name] = (world[track.Object.Limb] * track.Object.Offset).Inverse() * world[track.Object.Key];
            return (IReadOnlyDictionary<string, Xf>)parts.ToDictionary(p => p, p => pose.GetValueOrDefault(p, Xf.Identity));
        }).ToList();
        var places = poses.Select(p => PlacesOf(p)).ToList();
        var wanted = take.Stretches.SelectMany(s => new[] { Math.Round(s.From, 5), Math.Round(s.To, 5) }).ToHashSet();
        var used = new SortedSet<int>(Enumerable.Range(0, times.Count).Where(i => i == 0 || i == times.Count - 1 || wanted.Contains(times[i])));
        foreach (var (from, to) in used.Zip(used.Skip(1)).ToList()) Split(from, to);
        return new Motion(name, take.Body, take.Length, used.Select(i => new MotionKey(times[i], poses[i])).ToList(), take.Stretches, loops)
        {
            Used = take.Used is { } limbs ? limbs.Concat(bones.Select(b => b.Name)).ToHashSet() : null, Objects = bones,
        };

        List<Xf> PlacesOf(IReadOnlyDictionary<string, Xf> pose)
        {
            if (bones.Count == 0) return [];
            var world = take.Body.Solve(pose);
            return bones.Select(b => world[b.Limb] * b.Grip * pose[b.Name]).ToList();
        }

        double ObjectsOff(IReadOnlyDictionary<string, Xf> between, int index)
        {
            var moved = Enumerable.Range(0, bones.Count).Where(b => poses[index][bones[b].Name] is var place && (place.Position.Length() > ClosePlace || place.DegreesTo(Xf.Identity) > CloseTurn)).ToList();
            if (moved.Count == 0) return 0;
            var now = PlacesOf(between);
            return moved.Max(b => Math.Max(now[b].DegreesTo(places[index][b]) / CloseTurn, Vector3.Distance(now[b].Position, places[index][b].Position) / CloseObject));
        }

        void Split(int from, int to)
        {
            var (worst, at) = (1.0, -1);
            for (var i = from + 1; i < to; i++)
            {
                var share = (float)((times[i] - times[from]) / (times[to] - times[from]));
                var between = parts.ToDictionary(p => p, p => Xf.Blend(poses[from][p], poses[to][p], share));
                foreach (var part in parts)
                {
                    var off = Math.Max(between[part].DegreesTo(poses[i][part]) / CloseTurn, (between[part].Position - poses[i][part].Position).Length() / ClosePlace);
                    if (off > worst) (worst, at) = (off, i);
                }
                if (bones.Count > 0 && ObjectsOff(between, i) is var objects && objects > worst) (worst, at) = (objects, i);
            }
            if (at < 0) return;
            used.Add(at);
            Split(from, at);
            Split(at, to);
        }
    }
}
