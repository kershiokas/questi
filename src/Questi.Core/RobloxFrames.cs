using System.Numerics;

namespace Questi.Core;

public static class RobloxFrames
{
    private static readonly Quaternion Upright = Turn(-1, 0, 0, 0, 0, 1, 0, 1, 0);
    private static readonly Quaternion ToRight = Turn(0, 0, 1, 0, 1, 0, -1, 0, 0);
    private static readonly Quaternion ToLeft = Turn(0, 0, -1, 0, 1, 0, 1, 0, 0);

    private static readonly Dictionary<string, Quaternion> SixParts = new()
    {
        ["Torso"] = Upright, ["Head"] = Upright,
        ["Right Arm"] = ToRight, ["Right Leg"] = ToRight,
        ["Left Arm"] = ToLeft, ["Left Leg"] = ToLeft,
    };

    public static Rig On(Rig body)
    {
        if (body.Joints.Any(j => j.Frame != Quaternion.Identity) || body.Joints.Count != SixParts.Count || !body.Joints.All(j => SixParts.ContainsKey(j.Part))) return body;
        return body with { Joints = body.Joints.Select(j => j with { Frame = SixParts[j.Part] }).ToList() };
    }

    private static Quaternion Turn(params float[] numbers) => Xf.FromCFrame([0, 0, 0, .. numbers]).Rotation;
}
