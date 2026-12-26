namespace Questi.Core;

public sealed partial class Move
{
    private string LayeringPath => Path.Combine(Folder, "layers.json");

    public DateTime LayeringChanged => File.GetLastWriteTimeUtc(LayeringPath);

    public Layering ReadLayering() => File.Exists(LayeringPath) ? ProjectFiles.Read<Layering>(LayeringPath) : Layering.None;

    public Layering LayeringOf(int version) => ReadLayering().Of(version);

    public Layering NewestLayers => LayeringOf(LatestVersion);

    public Move? BaseOf(Layering layering) => layering.Over is { } over ? Underneath(over) : null;

    public Move? Base => BaseOf(NewestLayers);

    public string? BuiltOn => NewestLayers is var layering && BaseOf(layering) is { } below ? $"{(layering.Additive ? "Added to" : "Over")} {below.Description.Name}" : null;

    public bool CanMerge(int? version = null) => LayeringOf(version ?? LatestVersion) is { Additive: false } layering && BaseOf(layering) is not null;

    public string? MeansSomethingElse(int version) => ReadLayering() is var next && LayeringOf(version) is var then && next.MeansTheSameAs(then) ? null
        : $"Version {version} is {(then.Additive ? $"added to \"{then.Over}\"" : "not additive")}, the next one is {(next.Additive ? $"added to \"{next.Over}\", so it holds only differences" : "not, so it holds the whole motion")}. Write the whole animation anew.";

    public Layering ChangeLayering(Library library, Func<Layering, Layering> change, bool byAi) => ProjectFiles.Alone(LayeringPath, () =>
    {
        var (file, latest) = (ReadLayering(), LatestVersion);
        if (byAi && !file.ByAi) throw new ProjectProblem($"The user set the layers of {Description.Name} ({file.InWords}). Keep them, or suggest a change in a reply.");
        var shown = file.Of(latest);
        var changed = change(file) with { ByAi = byAi, Seen = DateTime.UtcNow };
        var known = BodiesWith(library, ReadCharacters()).Joints.Select(j => j.Part).ToList();
        if (changed.Parts?.FirstOrDefault(p => !known.Contains(p)) is { } strange) throw new ProjectProblem($"The body has no part \"{strange}\". It has: {string.Join(", ", known)}.");
        if (changed.Layer is < Layering.Lowest or > Layering.Highest) throw new ProjectProblem($"The layer must be from {Layering.Lowest} to {Layering.Highest}.");
        if (changed is { Additive: true, Over: null }) throw new ProjectProblem("An additive move needs another move to be added to.");
        if (changed.Over is not null)
        {
            if (changed is { Parts: null, Additive: false }) throw new ProjectProblem("A move that uses the whole body hides the one underneath. Choose its parts first, or make it additive.");
            if (!MayBeOver(library, changed.Over))
                throw new ProjectProblem($"{Description.Name} cannot be shown over \"{changed.Over}\". It works for: {string.Join(", ", MovesBelow(library).Select(m => Path.GetFileName(m.Folder)))}.");
        }
        var keepsLatest = !IsEmpty && !changed.MeansTheSameAs(shown);
        return WriteLayers(file, changed, keepsLatest ? latest : latest - 1);
    });

    public Layering? NextLayers => ReadLayering() is var next && next.MeansTheSameAs(NewestLayers) ? null : next;

    public int MergeLayers(Library library)
    {
        var take = Play(library);
        if (MixOf(library, take) is not { } mix) throw new ProjectProblem($"Nothing is below {Description.Name}, so there is nothing to merge.");
        var mixed = mix.Mixed();
        var names = string.Join(" and ", Bases(take.Layers!).Select(m => m.Description.Name));
        var merged = Animation.From(mixed, MergedCloseness, MostMergedPoses) with { Objects = mixed.ObjectHolds.Count == 0 ? null : mixed.ObjectHolds };
        TakeObjectsOver(library, mixed.Body, take.Layers!);
        merged.Play(Description.Name, ChooseBody(library));
        ProjectFiles.Alone(LayeringPath, () => WriteLayers(ReadLayering(), ReadLayering() with { Parts = null, Over = null, Additive = false, Seen = DateTime.UtcNow }, LatestVersion));
        return SaveVersion(library, merged, User, $"Merged with {names}");
    }

    private const double MergedCloseness = 0.4;
    private const int MostMergedPoses = 100;

    private void TakeObjectsOver(Library library, Rig body, Layering layering)
    {
        var own = BodyWith(library, ReadObjects()).Objects.Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var more = Bases(layering).SelectMany(m => m.ReadObjects().Named(BodiesWith(library, ReadCharacters()), library.ObjectCalled).Objects)
            .Where(o => body.Objects.Any(b => b.Name == o.Called && b.Limb == o.Limb) && own.Add(o.Called!)).ToList();
        if (more.Count > 0) ChangeObjects(library, placed => more.Aggregate(placed, (all, o) => new PlacedObjects(all.NextId + 1, [.. all.Objects, o with { Id = all.NextId }])));
    }

    public void LetTheAiChooseLayers() => ProjectFiles.Alone(LayeringPath, () =>
    {
        var changed = ReadLayering() with { ByAi = true };
        ProjectFiles.Write(LayeringPath, changed);
        return changed;
    });

    public IReadOnlyList<Move> MovesBelow(Library library)
    {
        string Joints(string body) => string.Join("|", library.BodyCalled(body).Joints.Select(j => $"{j.Parent}>{j.Part}").Order(StringComparer.Ordinal));
        var own = Joints(Description.Body);
        return Project.ReadMoves().Where(m => m.Folder != Folder && !m.BuildsOn(this) && library.Bodies.Any(b => b.Name == m.Description.Body) && Joints(m.Description.Body) == own).ToList();
    }

    public Take Layered(Library library, Take take, Func<double>? passed = null)
    {
        var layering = take.Layers ?? ReadLayering();
        if (MixOf(library, take) is not { } mix) return take.Only(layering.Parts);
        return (layering.Additive && mix.Fits ? mix.Mixed() : mix.InPlace(passed)) with { Loops = true };
    }

    public Take PlayShown(Library library, int? version = null) => Shown(library, Play(library, version));

    public Take Shown(Library library, Take take) => (take.Layers ?? ReadLayering()).Additive ? Layered(library, take) : take;

    private bool MayBeOver(Library library, string over) => Underneath(over) is { } under && MovesBelow(library).Any(m => m.Folder == under.Folder);

    private Layering WriteLayers(Layering file, Layering next, int keptUntil)
    {
        var own = FindVersions().Where(v => v <= keptUntil).Select(v => (Version: v, Layers: file.Of(v).ForVersion)).Where(v => !v.Layers.IsSameAs(next.ForVersion)).ToDictionary(v => v.Version, v => v.Layers);
        var written = next with { Versions = own.Count == 0 ? null : own };
        ProjectFiles.Write(LayeringPath, written);
        return written;
    }

    private int SaveWithLayersOf(Library library, int version, Animation animation, string changes)
    {
        ProjectFiles.Alone(LayeringPath, () =>
        {
            var file = ReadLayering();
            var wanted = file.Of(version);
            if (wanted.Over is { } over && !MayBeOver(library, over))
                wanted = wanted.Additive ? throw new ProjectProblem($"Version {version} is added to \"{over}\", which it cannot be added to any more.") : wanted with { Over = null };
            return wanted.ForVersion.IsSameAs(file.ForVersion) ? file : WriteLayers(file, wanted, LatestVersion);
        });
        return SaveVersion(library, animation, User, changes);
    }

    private Move? Underneath(string name) => Project.FindMoves().FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } folder ? Open(Project, folder) : null;
}
