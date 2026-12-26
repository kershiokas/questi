using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed partial record Animation
{
    [JsonPropertyName("usedPoses")]
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, BodyPose>>? UsedPoses { get; init; }

    private bool HasNamedPoses => Poses.Any(p => p.Parts?.Values.Any(v => v.Pose is not null || v.Amount is not null) == true);

    public Animation WithPosesOf(Rig body) => IsSaved || !HasNamedPoses ? this : this with
    {
        UsedPoses = Poses.SelectMany(p => p.Parts ?? new Dictionary<string, PartPose>()).Where(p => p.Value.Pose is not null).Select(p => (body.MemberOf(p.Key).Body, Name: p.Value.Pose!))
            .Where(u => u.Body.Poses.ContainsKey(u.Name)).GroupBy(u => u.Body.Name)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, BodyPose>)g.DistinctBy(u => u.Name).ToDictionary(u => u.Name, u => u.Body.Poses[u.Name])),
    };

    public Animation WithPosesOfToday(Rig body) => HasNamedPoses
        ? Opened(body, (part, name) => Used(body, part, name) is { } used && !(body.MemberOf(part).Body.Poses.TryGetValue(name, out var today) && today.IsLike(used))) : this;

    private Animation Opened(Rig body) => HasNamedPoses ? Opened(body, (_, _) => true) with { UsedPoses = null } : this;

    private Animation Opened(Rig body, Func<string, string, bool> wanted)
    {
        var anatomies = new Dictionary<string, Anatomy>();
        var problems = new List<string>();
        var opened = this with { Poses = Poses.Select(p => p.Parts is null ? p : p with { Parts = Open(p, p.Parts) }).ToList() };
        return problems.Count == 0 ? opened : throw new ProjectProblem("The animation has mistakes:\n" + string.Join("\n", problems.Distinct().Take(12).Select(p => "  " + p)));

        Dictionary<string, PartPose> Open(KeyPose pose, IReadOnlyDictionary<string, PartPose> parts)
        {
            var all = new Dictionary<string, PartPose>();
            foreach (var (part, turn) in parts)
            {
                if (turn.Pose is not { } name || !wanted(part, name))
                {
                    if (turn.Pose is null && turn.Amount is not null) problems.Add($"The pose at {Number(pose.At)}, {part}: \"amount\" needs a \"pose\".");
                    all[part] = turn;
                    continue;
                }
                var member = body.MemberOf(part);
                if (!anatomies.TryGetValue(member.Name, out var anatomy)) anatomies[member.Name] = anatomy = new Anatomy(member.Body);
                var known = Used(body, part, name) ?? member.Body.Poses.GetValueOrDefault(name);
                var amount = turn.Amount ?? 1;
                var meant = known?.For(member.Own(part), anatomy);
                if (known is null) problems.Add($"The pose at {Number(pose.At)}, {part}: there is no pose \"{name}\". There is: {(member.Body.Poses.Count == 0 ? "none for this body" : string.Join(", ", member.Body.Poses.Keys))}.");
                else if (meant is null) problems.Add($"The pose at {Number(pose.At)}: \"{name}\" is for {string.Join(" and ", known.Places(anatomy))}, not for {part}.");
                else if (amount is not (>= 0 and <= 1)) problems.Add($"The pose at {Number(pose.At)}, {part}: \"amount\" must be from 0 to 1.");
                else
                {
                    all[part] = turn with { Pose = null, Amount = null };
                    foreach (var (own, value) in meant.Parts)
                    {
                        var there = member.Prefix + own;
                        if (there == part) all[part] = new PartPose(turn.Bend + value.Bend * amount, turn.Side + value.Side * amount, turn.Twist + value.Twist * amount, turn.Move);
                        else if (!parts.ContainsKey(there)) all[there] = new PartPose(Math.Round(value.Bend * amount, 2), Math.Round(value.Side * amount, 2), Math.Round(value.Twist * amount, 2));
                    }
                }
            }
            return all;
        }
    }

    private BodyPose? Used(Rig body, string part, string name) => IsSaved && UsedPoses?.GetValueOrDefault(body.MemberOf(part).Body.Name) is { } used
        ? used.FirstOrDefault(u => u.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value : null;
}
