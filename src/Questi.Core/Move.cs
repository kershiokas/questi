namespace Questi.Core;

public sealed record MoveDescription(string Name, string Goal, string? From, string? While, string Body, string Holding, double Length = 1)
{
    public const double Shortest = 0.1;
    public const double Longest = 60;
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

    public Animation ReadDraft() => File.Exists(DraftPath) ? Animation.Read(DraftPath)
        : throw new ProjectProblem($"{Description.Name} has no draft. Make one with: questi draft");

    public Animation StartDraft(Library library, int? version = null, double? length = null)
    {
        var from = version ?? LatestVersion;
        var animation = ReadVersion(from) ?? (Description.From is null ? EmptyAnimation(library) : Animation.From(Play(library, from)));
        animation = animation with { By = null, Changes = null, Saved = null };
        if (length is { } wanted) animation = animation.WithLength(wanted);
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
        return Find(library.WaysToHold(body), w => w.Name, Description.Holding, "object").Body;
    }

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
