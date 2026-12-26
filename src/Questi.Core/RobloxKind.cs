namespace Questi.Core;

public static class RobloxKind
{
    private static readonly (string Name, string[] Parts)[] Kinds =
    [
        ("R15",
        [
            "LowerTorso", "UpperTorso", "Head", "LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperArm", "RightLowerArm", "RightHand",
            "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "RightUpperLeg", "RightLowerLeg", "RightFoot",
        ]),
        ("R6", ["Torso", "Head", "Left Arm", "Right Arm", "Left Leg", "Right Leg"]),
    ];

    public static string? Of(Rig body)
    {
        var parts = body.Joints.Select(j => j.Part).ToHashSet();
        return Kinds.FirstOrDefault(k => k.Parts.All(parts.Contains)).Name;
    }

    public static string? WarningFor(IEnumerable<Rig> bodies)
    {
        var others = bodies.Where(b => Of(b) is null).Select(b => b.Name).Distinct().ToList();
        return others.Count == 0 ? null : $"{string.Join(" and ", others)} {(others.Count == 1 ? "is" : "are")} not R15 or R6. In Roblox it only plays on a rig with the same joints.";
    }
}
