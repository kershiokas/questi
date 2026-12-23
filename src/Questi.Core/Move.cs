using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record MoveDescription(string Name, string Goal, string? From, string? While, string Body, string Holding, double Length = 1, bool? AutoLength = null)
{
    public const double Shortest = 0.1;
    public const double Longest = 60;

    [JsonIgnore]
    public string? LengthInWords => AutoLength switch
    {
        true => "Length: yours to decide. Choose what fits the motion, the length of the empty pose means nothing.",
        false => FormattableString.Invariant($"Length: the user wants {Length:0.###} s. Keep it unless a comment asks for another."),
        _ => null,
    };
}

public sealed class Move
{
    public const int FirstVersion = 1;

    private const string DescriptionFile = "move.json";
    private const string NotesFile = "comments.json";

    private Move(Project project, string folder, MoveDescription description)
    {
        Project = project;
        Folder = folder;
        Description = description;
    }

    public Project Project { get; }

    public string Folder { get; }

    public MoveDescription Description { get; }

    private string NotesPath => Path.Combine(Folder, NotesFile);

    public DateTime NotesChanged => File.GetLastWriteTimeUtc(NotesPath);

    public static bool IsMove(string folder) => File.Exists(Path.Combine(folder, DescriptionFile));

    internal static Move Create(Project project, string folder, MoveDescription description)
    {
        if (description.Length is not (>= MoveDescription.Shortest and <= MoveDescription.Longest))
            throw new ProjectProblem(FormattableString.Invariant($"The length must be from {MoveDescription.Shortest} to {MoveDescription.Longest} seconds."));
        if (IsMove(folder)) throw new ProjectProblem($"The project already has a move called \"{description.Name}\".");
        Project.NeedEmpty(folder);
        Directory.CreateDirectory(folder);
        ProjectFiles.Write(Path.Combine(folder, DescriptionFile), description);
        return new Move(project, folder, description);
    }

    public static Move Open(Project project, string folder)
    {
        if (!IsMove(folder)) throw new ProjectProblem($"There is no move in {folder}.");
        return new Move(project, folder, ProjectFiles.Read<MoveDescription>(Path.Combine(folder, DescriptionFile)));
    }

    public string DraftPath => Path.Combine(Folder, "draft.json");

    private string VersionsFolder => Path.Combine(Folder, "versions");

    public int LatestVersion => FindVersions()[^1];

    public IReadOnlyList<int> FindVersions() => !Directory.Exists(VersionsFolder) ? [FirstVersion]
        : Directory.EnumerateFiles(VersionsFolder, "v*.json")
            .Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f)[1..], out var number) ? number : 0)
            .Where(n => n > FirstVersion).Append(FirstVersion).Order().ToList();

    public Animation? ReadVersion(int version)
    {
        if (!FindVersions().Contains(version)) throw new ProjectProblem($"{Description.Name} has no version {version}. It has: {string.Join(", ", FindVersions())}.");
        return version == FirstVersion ? null : Animation.Read(VersionPath(version));
    }

    public Take Play(Library library, int? version = null)
    {
        var wanted = version ?? LatestVersion;
        var body = ChooseBody(library);
        if (ReadVersion(wanted) is { } animation) return animation.Play($"{Description.Name}, version {wanted}", body);
        if (Description.From is null) return Take.Empty(Description.Name, body, Description.Length);
        var move = Find(library.Moves, m => m.Name, Description.From, "move");
        return move.Play(Find(move.Scenes, s => s.Name, Description.While ?? "", "scene"), body);
    }

    public Take PlayDraft(Library library) => ReadDraft().Play($"{Description.Name}, draft", ChooseBody(library));

    public bool HasDraft => File.Exists(DraftPath);

    public Animation ReadDraft() => HasDraft ? Animation.Read(DraftPath)
        : throw new ProjectProblem($"{Description.Name} has no draft.");

    public Animation ReadAsAnimation(Library library, int? version = null)
    {
        var from = version ?? LatestVersion;
        return ReadVersion(from) ?? (Description.From is null ? EmptyAnimation(library) : Animation.From(Play(library, from)));
    }

    public Animation StartDraft(Library library, int? version = null, double? length = null)
    {
        var animation = ReadAsAnimation(library, version);
        return KeepDraft(library, length is { } wanted ? animation.WithLength(wanted) : animation);
    }

    public Animation KeepDraft(Library library, Animation animation)
    {
        animation = animation with { By = null, Changes = null, Saved = null };
        animation.Play(Description.Name, ChooseBody(library));
        File.WriteAllText(DraftPath, animation.Write());
        return animation;
    }

    public int SaveVersion(Library library, Animation animation, string by, string changes)
    {
        if (string.IsNullOrWhiteSpace(changes)) throw new ProjectProblem("Say in a few words what changed.");
        animation.Play(Description.Name, ChooseBody(library));
        Directory.CreateDirectory(VersionsFolder);
        return ProjectFiles.Alone(Path.Combine(Folder, "versions"), () =>
        {
            var number = LatestVersion + 1;
            var stamped = animation with { By = by.Trim(), Changes = changes.Trim(), Saved = DateTime.UtcNow };
            var fresh = Path.Combine(Folder, $"{Guid.NewGuid():N}.new");
            File.WriteAllText(fresh, stamped.Write());
            File.Move(fresh, VersionPath(number));
            return number;
        });
    }

    public int GoBackTo(Library library, int version) => SaveVersion(library,
        ReadVersion(version) ?? (Description.From is null ? EmptyAnimation(library) : Animation.From(Play(library, version), 0.5, 80)),
        "User", $"Back to version {version}");

    public IReadOnlyList<(GoodPart Good, Take Then)> GoodParts(Library library)
    {
        var known = FindVersions();
        return ReadNotes().Good.Where(g => known.Contains(g.Version)).Select(g => (g, Play(library, g.Version))).ToList();
    }

    private Animation EmptyAnimation(Library library)
    {
        var take = Play(library, FirstVersion);
        return new Animation(take.Length, [new KeyPose(0, "ready", Parts: take.Body.Joints.ToDictionary(j => j.Part, _ => new PartPose()))],
            take.Floor is { } floor ? Math.Round(floor, 3) : null);
    }

    private Rig ChooseBody(Library library)
    {
        var body = Find(library.Bodies, b => b.Name, Description.Body, "body");
        return File.Exists(ObjectsPath) ? BodyWith(library, ReadObjects(library))
            : Find(library.WaysToHold(body), w => w.Name, Description.Holding, "object").Body;
    }

    public Rig BodyWith(Library library, PlacedObjects placed)
    {
        var body = Find(library.Bodies, b => b.Name, Description.Body, "body");
        foreach (var item in placed.Objects)
            if (!body.Parts.ContainsKey(item.Limb)) throw new ProjectProblem($"{item.Object} belongs to {item.Limb}, which the body does not have.");
        return body with
        {
            Props = [.. body.Props, .. placed.Objects.SelectMany(o => o.Pieces(Find(library.Objects, m => m.Name, o.Object, "object")))],
        };
    }

    public PlacedObjects ReadObjects(Library library)
    {
        if (File.Exists(ObjectsPath)) return ProjectFiles.Read<PlacedObjects>(ObjectsPath);
        var held = library.Objects.FirstOrDefault(o => o.Name == Description.Holding);
        return held is null || held.Props.Count == 0 ? PlacedObjects.None : PlacedObjects.None.Add(held.Name, held.Props[0].Owner, Xf.Identity);
    }

    public PlacedObjects ChangeObjects(Library library, Func<PlacedObjects, PlacedObjects> change) => ProjectFiles.Alone(ObjectsPath, () =>
    {
        var changed = change(ReadObjects(library));
        BodyWith(library, changed);
        ProjectFiles.Write(ObjectsPath, changed);
        return changed;
    });

    public DateTime ObjectsChanged => File.GetLastWriteTimeUtc(ObjectsPath);

    private string ObjectsPath => Path.Combine(Folder, "objects.json");

    private string VersionPath(int version) => Path.Combine(VersionsFolder, $"v{version:000}.json");

    public string PictureOf(Comment comment, Take take)
    {
        if (comment.Drawing is null) throw new ProjectProblem($"Comment {comment.Id} has no drawing.");
        var path = Path.Combine(Folder, "drawings", $"comment_{comment.Id}.png");
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        DrawingSheet.Draw(take, comment.Drawing).Picture.SavePng(path);
        return path;
    }

    public (Picture Picture, IReadOnlyList<string> Words) Compare(Take take, Target target, Likeness likeness)
    {
        var reference = Project.ReadReferences().Find(likeness.Reference);
        var ours = Comparison.MatchingTimes(reference, likeness.Times, target.From ?? 0, target.To ?? take.Length);
        var theirs = Project.OpenSource(reference).Read(likeness.Times);
        return (Comparison.Draw(take, reference, theirs, likeness, ours, target.Part), Comparison.InWords(reference, likeness, ours));
    }

    public string ComparisonOf(Comment comment, Take take)
    {
        if (comment.Likeness is null) throw new ProjectProblem($"Comment {comment.Id} has no reference.");
        var path = Path.Combine(Folder, "comparisons", $"comment_{comment.Id}.png");
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Compare(take, comment.Target, comment.Likeness).Picture.SavePng(path);
        return path;
    }

    public IReadOnlyList<string> LikenessInWords(Comment comment, Take take)
    {
        if (comment.Likeness is not { } likeness) return [];
        var reference = Project.ReadReferences().Find(likeness.Reference);
        return Comparison.InWords(reference, likeness,
            Comparison.MatchingTimes(reference, likeness.Times, comment.Target.From ?? 0, comment.Target.To ?? take.Length));
    }

    public Notes ReadNotes() => File.Exists(NotesPath) ? ProjectFiles.Read<Notes>(NotesPath) : Notes.Empty;

    public Notes ChangeNotes(Func<Notes, Notes> change) => ProjectFiles.Alone(NotesPath, () =>
    {
        var changed = change(ReadNotes());
        ProjectFiles.Write(NotesPath, changed);
        return changed;
    });

    private static T Find<T>(IEnumerable<T> choices, Func<T, string> name, string wanted, string what)
    {
        foreach (var choice in choices)
            if (name(choice) == wanted) return choice;
        throw new ProjectProblem($"The move uses the {what} \"{wanted}\", which is not in Questi.");
    }
}
