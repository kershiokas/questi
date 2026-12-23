using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public sealed record Joint(string Name, string Parent, string Part, Xf C0, Xf InverseC1);

public sealed record Prop(string Name, string Owner, Vector3 Size, Xf Offset, Vector3? Base, Vector3? Tip)
{
    public string PlaceName => $"object on {Owner}";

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

    public string Note { get; init; } = "";

    public IEnumerable<Prop> Blades => Props.Where(p => p is { Base: not null, Tip: not null });

    public static Rig Load(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => LoadJson(path),
        ".glb" => GlbFile.LoadRig(path),
        var other => throw new NotSupportedException($"{other} files cannot be read as a body."),
    };

    private static Rig LoadJson(string path)
    {
        const string root = "HumanoidRootPart";
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var json = file.RootElement;
        var joints = json.GetProperty("joints").EnumerateArray().Select(j => new Joint(
            j.GetProperty("name").GetString()!,
            j.GetProperty("p0").GetString()!,
            j.GetProperty("p1").GetString()!,
            Xf.FromCFrame(j.GetProperty("c0").Floats()),
            Xf.FromCFrame(j.GetProperty("c1").Floats()).Inverse())).ToList();
        return new Rig
        {
            Name = json.TryGetProperty("name", out var name) ? name.GetString()! : Path.GetFileNameWithoutExtension(path),
            Root = root,
            Joints = ParentsFirst(joints, root),
            Parts = json.GetProperty("parts").EnumerateObject()
                .Where(p => p.Name != root).ToDictionary(p => p.Name, p => p.Value.Vector()),
            Props = Prop.ReadAll(json),
        };
    }

    public Dictionary<string, Xf> Solve(IReadOnlyDictionary<string, Xf> pose)
    {
        var world = new Dictionary<string, Xf>(Joints.Count + 1) { [Root] = Xf.Identity };
        foreach (var joint in Joints)
            world[joint.Part] = world[joint.Parent] * joint.C0 * pose.GetValueOrDefault(joint.Part, Xf.Identity) * joint.InverseC1;
        return world;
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
