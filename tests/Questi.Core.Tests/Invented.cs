using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public static class Invented
{
    public static Rig Spider()
    {
        var parts = new List<(string Name, string Parent, Vector3 Pivot, Vector3 Middle, Vector3 Size)> { ("belly", "root", new(0, 0, 0), new(0, 0, 0.5f), new(1, 1, 2)) };
        for (var leg = 0; leg < 8; leg++)
        {
            var (side, along) = (leg % 2 == 0 ? 1 : -1, -0.6f + leg / 2 * 0.4f);
            parts.Add(($"k{leg}", "belly", new(side * 0.5f, 0, along), new(side * 1, 0.25f, along), new(1, 0.2f, 0.2f)));
            parts.Add(($"m{leg}", $"k{leg}", new(side * 1.5f, 0.5f, along), new(side * 1.75f, 0, along), new(0.2f, 1, 0.2f)));
            parts.Add(($"f{leg}", $"m{leg}", new(side * 2, -0.5f, along), new(side * 2, -1, along), new(0.2f, 1, 0.2f)));
        }
        return Build(parts);
    }

    public static Rig Animal()
    {
        var parts = new List<(string Name, string Parent, Vector3 Pivot, Vector3 Middle, Vector3 Size)> { ("barrel", "root", new(0, 0, 0), new(0, 0, 0), new(1, 1, 3)) };
        foreach (var (name, side, along) in new[] { ("a", 1f, -1.2f), ("b", -1f, -1.2f), ("c", 1f, 1.2f), ("d", -1f, 1.2f) })
        {
            var x = side * 0.4f;
            parts.Add(($"{name}1", "barrel", new(x, -0.3f, along), new(x, -0.7f, along - 0.15f), new(0.3f, 0.8f, 0.3f)));
            parts.Add(($"{name}2", $"{name}1", new(x, -1.1f, along - 0.3f), new(x, -1.5f, along), new(0.25f, 0.9f, 0.25f)));
            parts.Add(($"{name}3", $"{name}2", new(x, -1.9f, along + 0.3f), new(x, -2.2f, along + 0.2f), new(0.2f, 0.6f, 0.2f)));
            parts.Add(($"{name}4", $"{name}3", new(x, -2.5f, along + 0.1f), new(x, -2.6f, along), new(0.3f, 0.2f, 0.4f)));
        }
        return Build(parts);
    }

    public static Rig RobotArm()
    {
        var parts = new List<(string Name, string Parent, Vector3 Pivot, Vector3 Middle, Vector3 Size)> { ("turntable", "root", new(0, 0, 0), new(0, 0.2f, 0), new(1, 0.4f, 1)) };
        for (var link = 0; link < 4; link++)
            parts.Add(($"link{link}", link == 0 ? "turntable" : $"link{link - 1}", new(0, 0.4f + link, 0), new(0, 0.9f + link, 0), new(0.3f, 1, 0.3f)));
        return Build(parts);
    }

    public static Rig Build(List<(string Name, string Parent, Vector3 Pivot, Vector3 Middle, Vector3 Size)> parts)
    {
        var middles = parts.ToDictionary(p => p.Name, p => p.Middle);
        middles["root"] = Vector3.Zero;
        return new Rig
        {
            Name = "Invented",
            Root = "root",
            Joints = parts.Select(p => new Joint(p.Name, p.Parent, p.Name,
                new Xf(p.Pivot - middles[p.Parent], Quaternion.Identity), new Xf(p.Middle - p.Pivot, Quaternion.Identity))).ToList(),
            Parts = parts.ToDictionary(p => p.Name, p => p.Size),
        };
    }
}
