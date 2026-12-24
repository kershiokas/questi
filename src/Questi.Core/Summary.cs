using System.Numerics;

namespace Questi.Core;

public sealed record Track(string Name, IReadOnlyList<Vector3> Places, double TopSpeed, double TopSpeedAt);

public sealed record Facing(string Part, IReadOnlyList<double> LeftTurn, IReadOnlyList<double> BackwardLean);

public sealed record Summary(IReadOnlyList<double> Times, IReadOnlyList<Track> Tracks, IReadOnlyList<Facing> Facings, bool EndsWhereItStarts)
{
    public static Summary Of(Take take, IReadOnlyList<double> times)
    {
        var skeleton = new Skeleton(take.Body);
        var worlds = times.Select(take.Place).ToList();
        var followed = skeleton.Ends.Where(take.Body.Parts.ContainsKey)
            .Select(part => (Name: part, Find: (Func<Dictionary<string, Xf>, Vector3>)(w => w[part].Position)))
            .Concat(NameTips(take.Body).Select(b => (
                b.Name, Find: (Func<Dictionary<string, Xf>, Vector3>)(w => b.Blade.TipIn(w))))).ToList();
        var steps = take.Times(Take.FrameRate);
        var every = steps.Select(take.Place).ToList();
        var tracks = followed.Select(f =>
        {
            var (top, at) = (0.0, 0.0);
            for (var i = 1; i < steps.Count; i++)
            {
                var span = steps[i] - steps[i - 1];
                if (span < 1e-6) continue;
                var speed = (f.Find(every[i]) - f.Find(every[i - 1])).Length() / span;
                if (speed > top) (top, at) = (speed, steps[i]);
            }
            return new Track(f.Name, worlds.Select(w => Named(f.Find(w))).ToList(), top, at);
        }).ToList();
        var facings = skeleton.Trunk.Select(part => new Facing(
            part,
            worlds.Select(w => w[part].Turn(-Vector3.UnitZ)).Select(f => Math.Atan2(-f.X + 0f, -f.Z) * 180 / Math.PI).ToList(),
            worlds.Select(w => w[part].Turn(Vector3.UnitY)).Select(u => Math.Atan2(u.Z, u.Y) * 180 / Math.PI).ToList())).ToList();
        var (first, last) = (take.Pose(0), take.Pose(take.Length));
        var same = first.All(p => p.Value.DegreesTo(last.GetValueOrDefault(p.Key, Xf.Identity)) < 2);
        return new Summary(times, tracks, facings, same);
    }

    private static IEnumerable<(string Name, Prop Blade)> NameTips(Rig body)
    {
        var used = new HashSet<string>();
        foreach (var blade in body.Blades)
        {
            var owner = body.Objects.FirstOrDefault(o => o.IsLoose && o.Id == blade.Object)?.Name ?? blade.Owner;
            var side = owner.StartsWith("Left") ? "Left" : owner.StartsWith("Right") ? "Right" : owner;
            var name = used.Contains("Tip" + side) ? "Tip" + owner : "Tip" + side;
            for (var number = 2; !used.Add(name); number++) name = $"Tip{owner}{number}";
            yield return (name, blade);
        }
    }

    private static Vector3 Named(Vector3 place) => new(place.X, place.Y, -place.Z);
}
