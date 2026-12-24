using System.Numerics;

namespace Questi.Core;

public static class RobloxRig
{
    public const string Root = "HumanoidRootPart";

    private const int HeadMesh = 0;

    private sealed record Link(string Name, RobloxItem Above, RobloxItem Below, Xf C0, Xf C1);

    public static Rig Load(string path)
    {
        var everything = RobloxFile.Read(path).SelectMany(i => i.Everything).ToList();
        var joints = Motors(everything).ToList();
        var moved = joints.Select(j => j.Below).ToHashSet();
        joints.AddRange(Constraints(everything).Where(j => moved.Add(j.Below)));
        if (joints.Count == 0) throw new InvalidDataException("The file has no character with joints in it. It needs Motor6D or AnimationConstraint joints.");
        var root = joints.Select(j => j.Above).FirstOrDefault(p => p.Name == Root) ?? joints.Select(j => j.Above).FirstOrDefault(p => joints.All(j => j.Below != p))
            ?? throw new InvalidDataException("The joints of the character go in a circle.");
        var reached = new HashSet<RobloxItem> { root };
        while (joints.FirstOrDefault(j => reached.Contains(j.Above) && !reached.Contains(j.Below)) is { } next) reached.Add(next.Below);
        joints = joints.Where(j => reached.Contains(j.Above) && reached.Contains(j.Below)).ToList();
        if (reached.GroupBy(p => p.Name).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new InvalidDataException($"Two parts of the character are called {twice.Key}.");
        return new Rig
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Root = root.Name,
            Joints = Rig.ParentsFirst(joints.Select(j => Joint.FromFrames(j.Name, j.Above.Name, j.Below.Name, j.C0, j.C1)).ToList(), root.Name),
            Parts = reached.Where(p => p != root).ToDictionary(p => p.Name, SizeOf),
        };
    }

    private static IEnumerable<Link> Motors(IReadOnlyList<RobloxItem> everything) =>
        from joint in everything
        where joint.Kind == "Motor6D"
        let above = joint.Link("Part0")
        let below = joint.Link("Part1")
        where above is not null && below is not null
        select new Link(joint.Name, above, below, PlaceOf(joint, "C0"), PlaceOf(joint, "C1"));

    private static IEnumerable<Link> Constraints(IReadOnlyList<RobloxItem> everything)
    {
        var holders = everything.SelectMany(i => i.Children.Select(c => (Child: c, Holder: i))).ToDictionary(p => p.Child, p => p.Holder);
        return from joint in everything
               where joint.Kind == "AnimationConstraint" && joint.Get<bool>("Enabled") != false
               let start = joint.Link("Attachment0")
               let end = joint.Link("Attachment1")
               where start is not null && end is not null
               let above = OnPart(start)
               let below = OnPart(end)
               where above.Part is not null && below.Part is not null && above.Part != below.Part
               select new Link(joint.Name, above.Part!, below.Part!, above.Place, below.Place);

        (RobloxItem? Part, Xf Place) OnPart(RobloxItem attachment)
        {
            var place = PlaceOf(attachment, "CFrame");
            var holder = holders.GetValueOrDefault(attachment);
            while (holder is { Kind: "Bone" or "Attachment" })
            {
                place = PlaceOf(holder, "CFrame") * place;
                holder = holders.GetValueOrDefault(holder);
            }
            return (holder, place);
        }
    }

    private static Xf PlaceOf(RobloxItem item, string name) => item.Get<Xf>(name) ?? Xf.Identity;

    private static Vector3 SizeOf(RobloxItem part)
    {
        var size = part.Get<Vector3>("size") ?? part.Get<Vector3>("Size") ?? Vector3.One;
        var mesh = part.Children.FirstOrDefault(c => c.Kind == "SpecialMesh" && c.Get<int>("MeshType") == HeadMesh);
        return mesh?.Get<Vector3>("Scale") is { } scale ? scale * size.Y : size;
    }
}
