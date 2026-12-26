using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record VersionLayers(IReadOnlyList<string>? Parts = null, string? Over = null, bool Additive = false)
{
    internal bool IsSameAs(VersionLayers other) => Over == other.Over && Additive == other.Additive && (Parts is null ? other.Parts is null : other.Parts is not null && Parts.SequenceEqual(other.Parts));
}

public sealed record Layering(IReadOnlyList<string>? Parts = null, int Layer = Layering.Usual, string? Over = null, bool ByAi = false, bool Additive = false)
{
    public const int Lowest = 1;
    public const int Usual = 3;
    public const int Highest = 6;

    public static Layering None { get; } = new(ByAi: true);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Seen { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<int, VersionLayers>? Versions { get; init; }

    internal VersionLayers ForVersion => new(Parts, Over, Additive);

    internal Layering Of(int version) => Versions?.TryGetValue(version, out var own) == true ? this with { Parts = own.Parts, Over = own.Over, Additive = own.Additive } : this;

    public bool MeansTheSameAs(Layering other) => Additive == other.Additive && (!Additive || Over == other.Over);

    [JsonIgnore]
    public bool IsUsual => Parts is null && Layer == Usual && Over is null;

    [JsonIgnore]
    public string InWords => $"{(Parts is null ? "whole body" : $"only {string.Join(", ", Parts)}")}, layer {Layer} of {Highest}{(Over is null ? "" : Additive ? $", added to \"{Over}\"" : $", shown over \"{Over}\"")}";

    public Layering With(string part, bool alone, Rig body, Anatomy anatomy)
    {
        var all = body.Joints.Select(j => j.Part).ToList();
        if (!all.Contains(part)) return this;
        var used = (Parts ?? all).ToHashSet();
        var changed = alone ? [part] : anatomy.PartsFrom([part]);
        if (used.Contains(part)) used.ExceptWith(changed);
        else used.UnionWith(changed);
        return used.Count == 0 ? this : this with { Parts = Whole(all.Where(used.Contains).ToList(), all) };
    }

    public static IReadOnlyList<string>? Chosen(Rig body, IReadOnlyList<string> from, IReadOnlyList<string> without)
    {
        var anatomy = new Anatomy(body);
        var all = body.Joints.Select(j => j.Part).ToList();
        IReadOnlySet<string> Named(IReadOnlyList<string> names) => anatomy.PartsFrom(names.Select(n => anatomy.StartOf(n)
            ?? throw new ProjectProblem($"The body has no part \"{n}\". It has: {string.Join(", ", all)}.")).ToList()).ToHashSet();
        var (used, left) = (from.Count == 0 ? all.ToHashSet() : Named(from), Named(without));
        var parts = all.Where(p => used.Contains(p) && !left.Contains(p)).ToList();
        return parts.Count == 0 ? throw new ProjectProblem("No part is left. A move needs at least one.") : Whole(parts, all);
    }

    private static List<string>? Whole(List<string> parts, List<string> all) => parts.Count == all.Count ? null : parts;
}
