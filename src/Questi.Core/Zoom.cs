using System.Numerics;

namespace Questi.Core;

public sealed class Zoom
{
    private const float Room = 1.3f;
    private const float SmallShare = 0.25f;
    private const float LeastShareOfBody = 0.08f;
    private const float ClearShare = 0.5f;
    private const float HiddenShare = 0.2f;
    private const float ClearlyBetter = 1.25f;
    private const int ProbeSize = 72;
    private const int MostGroups = 2;

    private static readonly (string Usual, string Otherwise)[] UsualViews = [("front", "back"), ("right", "left"), ("top", "corner")];

    private readonly Rig _body;
    private readonly IReadOnlyList<string> _parts;
    private readonly IReadOnlyList<Prop> _props;
    private readonly HashSet<string> _shown;
    private readonly Renderer _probe = new();
    private readonly Picture _probed = new(ProbeSize, ProbeSize);
    private readonly float _least;
    private (object? Worlds, Dictionary<string, double[]> Shares) _seen = (null, []);

    private Zoom(Rig body, IReadOnlyList<string> names, IReadOnlyList<string> parts, IReadOnlyList<Prop> props)
    {
        (_body, Names, _parts, _props) = (body, names, parts, props);
        _shown = parts.Where(body.Parts.ContainsKey).Concat(props.Select(p => p.PlaceName)).ToHashSet();
        _least = body.Size * LeastShareOfBody;
    }

    public IReadOnlyList<string> Names { get; }

    public static Zoom On(Rig body, IReadOnlyList<string> names)
    {
        var anatomy = new Anatomy(body);
        var unknown = names.FirstOrDefault(n => Find(body, anatomy, n) is null);
        if (unknown is not null) throw new ProjectProblem($"There is no part \"{unknown}\" to zoom on. There is: {string.Join(", ", KnownNames(body, anatomy))}.");
        return OnKnown(body, names) ?? throw new ProjectProblem("Zoom needs at least one part.");
    }

    public static Zoom? OnKnown(Rig body, IReadOnlyList<string> names)
    {
        var anatomy = new Anatomy(body);
        var found = names.Select(n => (Name: n, Found: Find(body, anatomy, n))).Where(f => f.Found is not null).ToList();
        return found.Count == 0 ? null : new Zoom(body, found.Select(f => f.Name).ToList(),
            found.SelectMany(f => f.Found!.Value.Parts).Distinct().ToList(), found.SelectMany(f => f.Found!.Value.Props).Distinct().ToList());
    }

    public static IReadOnlyList<Zoom> OnEachSmall(Rig body, IReadOnlyList<string> names)
    {
        var parents = body.Joints.ToDictionary(j => j.Part, j => j.Parent);
        var groups = new List<List<string>>();
        foreach (var name in names)
        {
            bool Touches(string other) => parents.GetValueOrDefault(name) == other || parents.GetValueOrDefault(other) == name;
            var near = groups.Where(g => g.Any(Touches)).ToList();
            groups.RemoveAll(near.Contains);
            groups.Add([.. near.SelectMany(g => g), name]);
        }
        var zooms = groups.Select(g => OnSmall(body, g)).ToList();
        return zooms.Count > MostGroups || zooms.Contains(null) ? [] : zooms.OfType<Zoom>().ToList();
    }

    public static Zoom? OnSmall(Rig body, IReadOnlyList<string> names) => OnKnown(body, names) is { IsSmall: true } zoom ? zoom : null;

    public bool IsSmall
    {
        get
        {
            var points = Points(_body.Solve(new Dictionary<string, Xf>())).ToList();
            return (points.Aggregate(Vector3.Max) - points.Aggregate(Vector3.Min)).Length() < _body.Size * SmallShare;
        }
    }

    public Vector3 Middle(IReadOnlyDictionary<string, Xf> world)
    {
        var places = _parts.Select(p => world[p].Position).Concat(_props.Select(p => (world[p.Owner] * p.Offset).Position)).ToList();
        return places.Aggregate(Vector3.Add) / places.Count;
    }

    public IEnumerable<Vector3> Points(IReadOnlyDictionary<string, Xf> world)
    {
        var corners = _parts.Where(_body.Parts.ContainsKey).SelectMany(p => Corners(world[p], _body.Parts[p])).Concat(_props.SelectMany(p => Corners(world[p.Owner] * p.Offset, p.Size))).ToList();
        return corners.Count > 0 ? corners : _parts.Select(p => world[p].Position);
    }

    public Camera Fit(IReadOnlyList<IReadOnlyDictionary<string, Xf>> worlds, float yaw, float pitch)
    {
        return Camera.Fit(worlds.SelectMany(w => Middle(w) is var middle ? Around(w).Select(p => p - middle) : []).ToList(), yaw, pitch);
    }

    public IEnumerable<Vector3> Around(IReadOnlyDictionary<string, Xf> world)
    {
        var middle = Middle(world);
        return Points(world).Select(p => middle + (p - middle) * Room).Concat(Corners(new Xf(middle, Quaternion.Identity), new Vector3(_least)));
    }

    public Camera Fit(IReadOnlyDictionary<string, Xf> world, float yaw, float pitch) => At(Fit([world], yaw, pitch), world);

    public Camera At(Camera camera, IReadOnlyDictionary<string, Xf> world) => camera with { Target = camera.Target + Middle(world) };

    public Camera FitClearly(IReadOnlyDictionary<string, Xf> world, float yaw, float pitch)
    {
        var wanted = Fit(world, yaw, pitch);
        var others = View.All.Select(v => Fit(world, v.Yaw, v.Pitch)).Select(c => (Camera: c, Seen: Seen(c, world))).ToList();
        var best = others.Max(o => o.Seen);
        return Seen(wanted, world) >= best * HiddenShare ? wanted : others.Where(o => o.Seen >= best * ClearShare).MaxBy(o => Vector3.Dot(o.Camera.Forward, wanted.Forward)).Camera;
    }

    public IReadOnlyList<View> ClearViews(IReadOnlyList<IReadOnlyDictionary<string, Xf>> worlds, int count)
    {
        var seen = SeenFrom(worlds);
        double Share(string name) => seen[name].Average();
        return UsualViews.Select(v => Share(v.Usual) < ClearShare && Share(v.Otherwise) > Share(v.Usual) * ClearlyBetter ? v.Otherwise : v.Usual)
            .OrderByDescending(v => Share(v) >= ClearShare).Take(count).Select(Called).ToList();
    }

    public IReadOnlyList<int> HardlySeen(IReadOnlyList<IReadOnlyDictionary<string, Xf>> worlds, View view) =>
        _shown.Count == 0 ? [] : Enumerable.Range(0, worlds.Count).Where(i => SeenFrom(worlds)[view.Name][i] < HiddenShare).ToList();

    private Dictionary<string, double[]> SeenFrom(IReadOnlyList<IReadOnlyDictionary<string, Xf>> worlds)
    {
        if (ReferenceEquals(_seen.Worlds, worlds)) return _seen.Shares;
        var counts = View.All.ToDictionary(v => v.Name, v => Fit(worlds, v.Yaw, v.Pitch) is var camera ? worlds.Select(w => Seen(At(camera, w), w)).ToArray() : []);
        var best = worlds.Select((_, i) => Math.Max(1, counts.Values.Max(c => c[i]))).ToList();
        _seen = (worlds, counts.ToDictionary(c => c.Key, c => c.Value.Select((seen, i) => seen / (double)best[i]).ToArray()));
        return _seen.Shares;
    }

    private int Seen(Camera camera, IReadOnlyDictionary<string, Xf> world)
    {
        _probe.Draw(_probed, camera, _body, world, null);
        return _probe.CountOf(_shown);
    }

    private static View Called(string name) => View.All.First(v => v.Name == name);

    private static (IReadOnlyList<string> Parts, IReadOnlyList<Prop> Props)? Find(Rig body, Anatomy anatomy, string name)
    {
        bool Is(string other) => other.Equals(name, StringComparison.OrdinalIgnoreCase);
        if (body.Props.Where(p => Is(p.PlaceName)).ToList() is { Count: > 0 } pieces) return ([], pieces);
        if (body.ObjectCalled(name) is { } item) return ([], body.Props.Where(p => p.Object == item.Id).ToList());
        if (body.Joints.Select(j => j.Part).Concat(body.Parts.Keys).FirstOrDefault(Is) is { } part) return (WithSmallOnes(body, anatomy, part), []);
        if (anatomy.StartOf(name) is { } start) return (anatomy.LimbOf(start), []);
        if (anatomy.Find(name) is not { } point) return null;
        return point.Object is { } id ? ([], body.Props.Where(p => p.Object == id).ToList()) : (WithSmallOnes(body, anatomy, point.Part), []);
    }

    private static IReadOnlyList<string> WithSmallOnes(Rig body, Anatomy anatomy, string part)
    {
        var rest = body.RestOnItsOwn();
        var reach = body.Parts.TryGetValue(part, out var size) ? size.Length() : float.MaxValue;
        bool IsSmall(IReadOnlyList<string> branch) => branch.Where(body.Parts.ContainsKey).SelectMany(p => Corners(rest[p], body.Parts[p]))
            .All(p => Vector3.Distance(p, anatomy.PivotOf(branch[0])) <= reach);
        return [part, .. body.Joints.Where(j => j.Parent == part).Select(j => anatomy.PartsFrom([j.Part])).Where(IsSmall).SelectMany(b => b)];
    }

    private static IEnumerable<string> KnownNames(Rig body, Anatomy anatomy) =>
        body.Parts.Keys.Concat(anatomy.Points.Select(p => p.Name)).Concat(body.Objects.Select(o => o.Name)).Concat(body.Props.Select(p => p.PlaceName)).Distinct();

    private static IEnumerable<Vector3> Corners(Xf place, Vector3 size) => Enumerable.Range(0, 8).Select(i => place.Apply(Box.Corner(size, i)));
}
