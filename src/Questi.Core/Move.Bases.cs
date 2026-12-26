namespace Questi.Core;

public sealed record CheckedMove(IReadOnlyList<Finding> Findings, IReadOnlyList<Finding> FromBase, Move? Base);

public sealed record BaseChange(Move Base, int From, int To)
{
    public string InWords => $"{Base.Description.Name} went from version {From} to {To}";
}

public sealed record AfterChange(Move Move, IReadOnlyList<BaseChange> Changes, IReadOnlyList<Finding> Findings);

public sealed partial class Move
{
    private const double MuchWorse = 1.25;

    public IReadOnlyList<Move> FindBuiltOnThis() => Project.ReadMoves().Where(m => m.Folder != Folder && m.BuildsOn(this)).ToList();

    public CheckedMove Check(Library library, Take take) => Check(library, take, null);

    public AfterChange? SinceBasesChanged(Library library)
    {
        var latest = LatestVersion;
        if (ReadVersion(latest)?.Saved is not { } saved) return null;
        var layering = ReadLayering();
        var since = layering.Seen is { } seen && seen > saved ? seen : saved;
        var changes = Bases(LayeringOf(latest)).Select(m => new BaseChange(m, m.VersionAt(since), m.LatestVersion)).Where(c => c.From != c.To).ToList();
        if (changes.Count == 0) return null;
        var then = changes.ToDictionary(c => c.Base.Folder, c => c.From);
        var take = Play(library, latest);
        var (before, now) = (Check(library, take, then), Check(library, take, null));
        var known = before.Findings.Concat(before.FromBase).ToList();
        var good = ReadNotes().Good is { Count: > 0 } marks && MixOf(library, take, then)?.Mixed() is { } was && MixOf(library, take)?.Mixed() is { } finished
            ? new MotionCheck(finished, marks.Select(g => (g, was)).ToList()).GoodPartsChanged().Select(f => f with { Level = Level.Look }) : [];
        return new AfterChange(this, changes, [.. now.Findings.Where(f => !IsKnown(f, known)), .. good]);
    }

    public void AcceptBases() => ProjectFiles.Alone(LayeringPath, () =>
    {
        var changed = ReadLayering() with { Seen = DateTime.UtcNow };
        ProjectFiles.Write(LayeringPath, changed);
        return changed;
    });

    public LayerMix? MixOf(Library library, Take take, IReadOnlyDictionary<string, int>? versions = null)
    {
        var stack = Stack(library, take, versions).ToList();
        return stack.Count < 2 ? null : new LayerMix(stack);
    }

    private int VersionAt(DateTime moment) => FindVersions().Reverse().FirstOrDefault(v => v == FirstVersion || ReadVersion(v)?.Saved <= moment, FirstVersion);

    private CheckedMove Check(Library library, Take take, IReadOnlyDictionary<string, int>? versions)
    {
        var layering = take.Layers ?? ReadLayering();
        var parts = layering.Parts;
        var own = take.Only(parts);
        var good = GoodParts(library).ToLookup(g => g.Then.Layers!.MeansTheSameAs(layering));
        var mine = new MotionCheck(own, good[true].Select(g => (g.Good, g.Then.Only(parts))).ToList());
        var switched = good[false].Any() ? new MotionCheck(Finished(library, take, versions), good[false].Select(g => (g.Good, Finished(library, g.Then, versions))).ToList()).GoodPartsChanged() : [];
        if (BaseOf(layering) is not { } under || MixOf(library, take, versions) is not { } mix) return new CheckedMove([.. switched, .. mine.Run().Where(f => parts?.Contains(f.Part) != false)], [], null);
        var below = under.Play(library, versions?.GetValueOrDefault(under.Folder, under.LatestVersion));
        var there = new MotionCheck(under.Finished(library, below, versions)).Run();
        var first = own.Body.Joints[0].Part;
        var all = mix.FindProblems().Select(text => new Finding(Level.Look, "layer", first, 0, take.Length, 0, 0, text)).Concat(new MotionCheck(mix.Mixed()).Run()).ToList();
        return new CheckedMove(switched.Concat(mine.GoodPartsChanged()).Concat(all.Where(f => !IsKnown(f, there))).OrderBy(f => f.Level).ThenBy(f => f.From).ToList(), all.Where(f => IsKnown(f, there)).ToList(), under);
    }

    private static bool IsKnown(Finding found, IReadOnlyList<Finding> known) => known.Any(k => k.Kind == found.Kind && k.Part == found.Part && k.Level <= found.Level && found.Amount <= k.Amount * MuchWorse);

    private Take Finished(Library library, Take take, IReadOnlyDictionary<string, int>? versions) => MixOf(library, take, versions)?.Mixed() ?? take.Only(take.Layers?.Parts);

    private bool BuildsOn(Move other) => Bases(NewestLayers).Concat(Bases(ReadLayering())).Any(m => m.Folder == other.Folder);

    private IEnumerable<Move> Bases(Layering layering, IReadOnlyDictionary<string, int>? versions = null)
    {
        var seen = new HashSet<string> { Folder };
        for (var below = BaseOf(layering); below is not null && seen.Add(below.Folder); below = below.BaseOf(below.LayeringOf(versions?.TryGetValue(below.Folder, out var version) == true ? version : below.LatestVersion))) yield return below;
    }

    private IEnumerable<StackedMove> Stack(Library library, Take take, IReadOnlyDictionary<string, int>? versions) =>
        Bases(take.Layers ?? ReadLayering(), versions).Select(m => (Move: m, Take: m.Play(library, versions?.GetValueOrDefault(m.Folder, m.LatestVersion)))).Select(m => new StackedMove(m.Move.Description.Name, m.Take, m.Take.Layers!))
            .Reverse().Append(new StackedMove(Description.Name, take, take.Layers ?? ReadLayering()));
}
