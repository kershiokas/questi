using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public sealed record Joint(string Name, string Parent, string Part, Xf C0, Xf InverseC1)
{
    public Quaternion Frame { get; init; } = Quaternion.Identity;

    public static Joint FromFrames(string name, string parent, string part, Xf c0, Xf c1)
    {
        var straight = new Xf(Vector3.Zero, Quaternion.Normalize(c0.Rotation * Quaternion.Conjugate(c1.Rotation)));
        return new Joint(name, parent, part, new Xf(c0.Position, Quaternion.Identity), straight * new Xf(-c1.Position, Quaternion.Identity)) { Frame = c0.Rotation };
    }

    public Xf ToOwnFrame(Xf turn) => new Xf(Vector3.Zero, Quaternion.Conjugate(Frame)) * turn * new Xf(Vector3.Zero, Frame);

    public Xf FromOwnFrame(Xf turn) => new Xf(Vector3.Zero, Frame) * turn * new Xf(Vector3.Zero, Quaternion.Conjugate(Frame));
}

public sealed record Prop(string Name, string Owner, Vector3 Size, Xf Offset, Vector3? Base, Vector3? Tip,
    IReadOnlyList<Mesh>? Meshes = null, float Scale = 1)
{
    public int? Object { get; init; }

    public string PlaceName { get; init; } = $"object on {Owner}";

    public Vector3 TipIn(IReadOnlyDictionary<string, Xf> world) => (world[Owner] * Offset).Apply(Tip ?? Vector3.Zero);

    internal static List<Prop> ReadAll(JsonElement json) =>
        !json.TryGetProperty("gear", out var gear) ? [] : gear.EnumerateArray().Select(g => new Prop(
            g.GetProperty("name").GetString()!,
            g.GetProperty("owner").GetString()!,
            g.GetProperty("size").Vector(),
            Xf.FromCFrame(g.GetProperty("rel").Floats()),
            g.TryGetProperty("base", out var b) ? b.Vector() : null,
            g.TryGetProperty("tip", out var t) ? t.Vector() : null)).ToList();
}

public sealed record Rig
{
    public required string Name { get; init; }
    public required string Root { get; init; }
    public required IReadOnlyList<Joint> Joints { get; init; }
    public required IReadOnlyDictionary<string, Vector3> Parts { get; init; }
    public IReadOnlyList<Prop> Props { get; init; } = [];
    public IReadOnlyDictionary<string, IReadOnlyList<Mesh>> Meshes { get; init; } = new Dictionary<string, IReadOnlyList<Mesh>>();

    public IReadOnlyList<Skin> Skins { get; init; } = [];

    public Rig? AsInFile { get; init; }

    public string Note { get; init; } = "";

    public Setup Setup { get; init; } = Setup.None;

    public IReadOnlyList<BodyPoint> ObjectPoints { get; init; } = [];

    public IReadOnlyList<RigObject> Objects { get; init; } = [];

    public Rig? AsPlaced { get; init; }

    public IReadOnlyList<Member> Members { get; init; } = [];

    public IReadOnlyList<Member> Everyone => Members.Count > 0 ? Members : [new Member("", this, Xf.Identity)];

    public JointLimits Limits { get; init; } = JointLimits.None;

    public IReadOnlyDictionary<string, BodyPose> Poses { get; init; } = new Dictionary<string, BodyPose>();

    public JointLimits ReadyLimits { get; init; } = JointLimits.None;

    public JointLimits LimitsOfOldVersions { get; init; } = JointLimits.None;

    public IReadOnlyDictionary<string, JointLimits>? LimitsAtSaving { get; init; }

    public string? Source { get; init; }

    public bool HasUprightAngles { get; init; }

    public double Gravity { get; init; } = ProjectDescription.UsualGravity;

    public IEnumerable<Prop> Blades => Props.Where(p => p is { Base: not null, Tip: not null });

    public float Size
    {
        get
        {
            if (Members.Count > 0) return Members.Max(m => m.Body.Size);
            var outline = Outline(Solve(new Dictionary<string, Xf>()), false).ToList();
            return outline.Count == 0 ? 0 : (outline.Aggregate(Vector3.Max) - outline.Aggregate(Vector3.Min)).Length();
        }
    }

    public static Rig Load(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => LoadJson(path),
        ".glb" => GlbFile.LoadRig(path),
        ".rbxm" or ".rbxmx" => RobloxRig.Load(path),
        var other => throw new NotSupportedException($"{other} files cannot be read as a body."),
    };

    private static Rig LoadJson(string path)
    {
        const string root = "HumanoidRootPart";
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var json = file.RootElement;
        var joints = json.GetProperty("joints").EnumerateArray().Select(j => Joint.FromFrames(
            j.GetProperty("name").GetString()!,
            j.GetProperty("p0").GetString()!,
            j.GetProperty("p1").GetString()!,
            Xf.FromCFrame(j.GetProperty("c0").Floats()),
            Xf.FromCFrame(j.GetProperty("c1").Floats()))).ToList();
        return new Rig
        {
            Name = json.TryGetProperty("name", out var name) ? name.GetString()! : Path.GetFileNameWithoutExtension(path),
            Root = root,
            Joints = ParentsFirst(joints, root),
            Parts = json.GetProperty("parts").EnumerateObject()
                .Where(p => p.Name != root).ToDictionary(p => p.Name, p => p.Value.Vector()),
        };
    }

    public static Rig Together(Rig first, IReadOnlyList<Member> others)
    {
        if (others.Count == 0) return first;
        var members = others.Prepend(new Member("", first, Xf.Identity)).ToList();
        return first with
        {
            Members = members,
            Joints = members.SelectMany(m => m.Body.Joints.Select(j => j with { Name = m.Prefix + j.Name, Parent = m.Prefix + j.Parent, Part = m.Prefix + j.Part })).ToList(),
            Parts = members.SelectMany(m => m.Body.Parts.Select(p => (Name: m.Prefix + p.Key, p.Value))).ToDictionary(p => p.Name, p => p.Value),
            Meshes = members.SelectMany(m => m.Body.Meshes.Select(p => (Name: m.Prefix + p.Key, p.Value))).ToDictionary(p => p.Name, p => p.Value),
            Skins = members.SelectMany(m => m.Prefix.Length == 0 ? m.Body.Skins : m.Body.Skins.Select(s => s.Named(b => m.Prefix + b))).ToList(),
            Props = members.SelectMany(m => m.Prefix.Length == 0 ? m.Body.Props : m.Body.Props.Select(p => p with { Owner = m.Prefix + p.Owner, PlaceName = $"object on {m.Prefix}{p.Owner}" })).ToList(),
        };
    }

    public Member MemberOf(string part) => Members.Count == 0 ? Everyone[0]
        : Members.Where(m => part.StartsWith(m.Prefix, StringComparison.Ordinal)).MaxBy(m => m.Prefix.Length)!;

    public string WhoOf(string part) => Members.Count == 0 ? "" : MemberOf(part).Name;

    public string OwnName(string part) => Members.Count == 0 ? part : MemberOf(part).Own(part);

    public JointLimit? NormalRangeOf(string part) => Members.Count == 0 ? Limits.For(part) : MemberOf(part) is var member ? member.Body.Limits.For(member.Own(part)) : null;

    public JointLimit? LimitOf(string part)
    {
        if (LimitsAtSaving is null) return NormalRangeOf(part);
        var member = MemberOf(part);
        return LimitsAtSaving.GetValueOrDefault(member.Body.Name)?.For(Members.Count == 0 ? part : member.Own(part));
    }

    public Xf PlaceOfRoot(string root) => Members.FirstOrDefault(m => m.Root == root)?.Place ?? Xf.Identity;

    public bool IsRoot(string part) => part == Root || Members.Any(m => m.Root == part);

    public Joint? CarrierOf(string who) => Everyone.FirstOrDefault(m => m.Name == who) is { } member ? Joints.FirstOrDefault(j => j.Parent == member.Root) : null;

    public bool CanMoveWhole(string who) => Everyone.FirstOrDefault(m => m.Name == who) is { } member && CarrierOf(who) is not null && !Parts.ContainsKey(member.Root);

    public Rig Alone(Member member)
    {
        if (Members.Count == 0) return this;
        bool Has(string part) => MemberOf(part).Name == member.Name;
        return member.Body with
        {
            Gravity = Gravity,
            LimitsAtSaving = LimitsAtSaving,
            Props = Props.Where(p => Has(p.Owner)).Select(p => p with { Owner = member.Own(p.Owner), PlaceName = $"object on {member.Own(p.Owner)}" }).ToList(),
            ObjectPoints = ObjectPoints.Where(p => Has(p.Part)).Select(p => p with { Part = member.Own(p.Part) }).ToList(),
            Objects = Objects.Where(o => Has(o.Limb)).Select(o => o with { Limb = member.Own(o.Limb) }).ToList(),
        };
    }

    public Dictionary<string, Xf> RestOnItsOwn() => Solve(new Dictionary<string, Xf>(), true);

    public Dictionary<string, Xf> Solve(IReadOnlyDictionary<string, Xf> pose, bool eachOnItsOwn = false)
    {
        var world = new Dictionary<string, Xf>(Joints.Count + 1) { [Root] = Xf.Identity };
        foreach (var member in Members) world[member.Root] = eachOnItsOwn ? Xf.Identity : member.Place;
        foreach (var joint in Joints)
            world[joint.Part] = world[joint.Parent] * joint.C0 * pose.GetValueOrDefault(joint.Part, Xf.Identity) * joint.InverseC1;
        foreach (var item in Objects)
            if (item.IsLoose) world[item.Key] = world[item.Limb] * item.Offset;
        return world;
    }

    public RigObject? ObjectCalled(string name) => Objects.FirstOrDefault(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public Rig WithLoose(IReadOnlyCollection<int> ids)
    {
        if (ids.Count == 0) return this;
        var loose = Objects.Where(o => ids.Contains(o.Id)).ToDictionary(o => o.Id, o => o with { IsLoose = true });
        RigObject? Of(int? id) => id is { } known ? loose.GetValueOrDefault(known) : null;
        return this with
        {
            Objects = Objects.Select(o => loose.GetValueOrDefault(o.Id, o)).ToList(),
            Props = Props.Select(p => Of(p.Object) is { } item ? p with { Owner = item.Key, Offset = item.Offset.Inverse() * p.Offset, PlaceName = p.PlaceName } : p).ToList(),
            ObjectPoints = ObjectPoints.Select(p => Of(p.Object) is { } item ? p with { Part = item.Key, Offset = item.Offset.Inverse() * p.Offset } : p).ToList(),
        };
    }

    public Dictionary<string, Xf> Shifted(IReadOnlyDictionary<string, Xf> pose, Vector3 shift, string who = "")
    {
        var moved = new Dictionary<string, Xf>(pose);
        var root = Root;
        if (who.Length > 0 && Members.First(m => m.Name == who) is var member) (root, shift) = (member.Root, Vector3.Transform(shift, Quaternion.Conjugate(member.Place.Rotation)));
        foreach (var joint in Joints.Where(j => j.Parent == root))
        {
            var now = pose.GetValueOrDefault(joint.Part, Xf.Identity);
            moved[joint.Part] = now with { Position = now.Position + Vector3.Transform(shift, Quaternion.Conjugate(joint.C0.Rotation)) };
        }
        return moved;
    }

    public Dictionary<string, Xf> Moved(IReadOnlyDictionary<string, Xf> pose, Xf by, string who)
    {
        var moved = new Dictionary<string, Xf>(pose);
        if (by == Xf.Identity) return moved;
        var member = Everyone.First(m => m.Name == who);
        foreach (var joint in Joints.Where(j => j.Parent == member.Root))
        {
            var start = member.Place * joint.C0;
            moved[joint.Part] = start.Inverse() * by * start * pose.GetValueOrDefault(joint.Part, Xf.Identity);
        }
        return moved;
    }

    public IEnumerable<KeyValuePair<string, Vector3>> PartsOf(string who) => Members.Count == 0 ? Parts : Parts.Where(p => WhoOf(p.Key) == who);

    public Vector3 MiddleOfWeight(IReadOnlyDictionary<string, Xf> world, string who = "")
    {
        var (sum, weight) = (Vector3.Zero, 0f);
        foreach (var (part, size) in PartsOf(who))
        {
            var share = MathF.Max(1e-6f, size.X * size.Y * size.Z);
            sum += world[part].Position * share;
            weight += share;
        }
        return weight > 0 ? sum / weight : Vector3.Zero;
    }

    public IEnumerable<Vector3> Outline(IReadOnlyDictionary<string, Xf> world, bool withProps) =>
        Parts.SelectMany(p => Corners(world[p.Key], p.Value))
            .Concat(withProps ? Props.SelectMany(p => Corners(world[p.Owner] * p.Offset, p.Size)) : []);

    private static IEnumerable<Vector3> Corners(Xf place, Vector3 size) =>
        Enumerable.Range(0, 8).Select(i => place.Apply(Box.Corner(size, i)));

    public float LowestPoint(IReadOnlyDictionary<string, Xf> world)
    {
        var lowest = float.MaxValue;
        foreach (var (name, size) in Parts)
        {
            if (!world.TryGetValue(name, out var place)) continue;
            for (var corner = 0; corner < 8; corner++)
                lowest = MathF.Min(lowest, place.Apply(Box.Corner(size, corner)).Y);
        }
        return lowest;
    }

    internal static List<Joint> ParentsFirst(List<Joint> joints, string root)
    {
        var known = new HashSet<string> { root };
        var waiting = new List<Joint>(joints);
        var sorted = new List<Joint>(joints.Count);
        while (waiting.Count > 0)
        {
            var ready = waiting.Where(j => known.Contains(j.Parent)).ToList();
            if (ready.Count == 0)
                throw new InvalidDataException($"Joints not connected to {root}: {string.Join(", ", waiting.Select(j => j.Name))}");
            foreach (var joint in ready)
            {
                known.Add(joint.Part);
                sorted.Add(joint);
                waiting.Remove(joint);
            }
        }
        return sorted;
    }
}
