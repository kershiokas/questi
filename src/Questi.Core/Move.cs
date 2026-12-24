namespace Questi.Core;

public sealed record MoveDescription(string Name, string Goal, string? From, string Body, double Length = 1, bool? AutoLength = null)
{
    public const double Shortest = 0.1;
    public const double Longest = 60;

    internal string? LengthInWords(double? chosenLater) => AutoLength switch
    {
        _ when chosenLater is { } later => FormattableString.Invariant($"Length: the user made it {later:0.###} s. Keep it unless a comment asks for another."),
        true => "Length: yours to decide. Choose what fits the motion, the length of the empty pose means nothing.",
        false => FormattableString.Invariant($"Length: the user wants {Length:0.###} s. Keep it unless a comment asks for another."),
        _ => null,
    };
}

public sealed class Move : IObjectHolder
{
    public const int FirstVersion = 1;

    private const string User = "User";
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

    internal static Move Create(Project project, string folder, MoveDescription description, Action<string>? prepare = null)
    {
        if (description.Length is not (>= MoveDescription.Shortest and <= MoveDescription.Longest))
            throw new ProjectProblem(FormattableString.Invariant($"The length must be from {MoveDescription.Shortest} to {MoveDescription.Longest} seconds."));
        if (IsMove(folder)) throw new ProjectProblem($"The project already has a move called \"{description.Name}\".");
        Project.NeedEmpty(folder);
        Directory.CreateDirectory(folder);
        prepare?.Invoke(folder);
        ProjectFiles.Write(Path.Combine(folder, DescriptionFile), description);
        return new Move(project, folder, description);
    }

    public void Delete()
    {
        if (!IsMove(Folder)) throw new ProjectProblem($"There is no move in {Folder}.");
        Trash.Take(Folder);
    }

    public static Move Open(Project project, string folder)
    {
        if (!IsMove(folder)) throw new ProjectProblem($"There is no move in {folder}.");
        return new Move(project, folder, ProjectFiles.Read<MoveDescription>(Path.Combine(folder, DescriptionFile)));
    }

    internal static string ImportIn(string folder) => Path.Combine(folder, "import" + RobloxAnimation.Ending);

    public string DraftPath => Path.Combine(Folder, "draft.json");

    private string VersionsFolder => Path.Combine(Folder, "versions");

    public int LatestVersion => FindVersions()[^1];

    public bool IsEmpty => Description.From is null && LatestVersion == FirstVersion;

    public string? GoalToSend(Notes notes) => Description.Goal.Length > 0 && notes.Comments.Count == 0 && IsEmpty ? $"Make this move. {Description.Goal}" : null;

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
        if (File.Exists(ImportIn(Folder))) return RobloxClip.Read(ImportIn(Folder))[0].Play(Description.Name, library.WithRobloxFrames(library.BodyCalled(Description.Body))) with { Body = body };
        if (Description.From is null) return Take.Empty(Description.Name, body, Description.Length);
        throw new ProjectProblem($"{Description.Name} was imported from {Description.From}, but its {Path.GetFileName(ImportIn(Folder))} is missing.");
    }

    public Take PlayDraft(Library library) => ReadDraft().Play($"{Description.Name}, draft", ChooseBody(library));

    public bool HasDraft => File.Exists(DraftPath);

    public Animation ReadDraft() => HasDraft ? Animation.Read(DraftPath)
        : throw new ProjectProblem($"{Description.Name} has no draft.");

    public string ExportToRoblox(Library library, int? version = null, bool loops = false, string? path = null) => Export(library, version, loops, path).Path;

    public ExportedFile Export(Library library, int? version = null, bool loops = false, string? path = null, bool inPlace = false)
    {
        var motions = ToRobloxMotions(library, version, loops, inPlace);
        var name = Path.Combine(Project.ExportsFolder, Path.GetFileName(Folder));
        if (motions.Count == 1) return Export(motions[0].Motion, path, name);
        string? Named(string? start, string who) => start is null || who.Length == 0 ? start : $"{Path.ChangeExtension(start, null)}_{Project.FolderNameFor(who)}{(start.EndsWith(RobloxAnimation.Ending) ? RobloxAnimation.Ending : "")}";
        var files = motions.Select(m => Export(m.Motion, Named(path, m.Who.Name), Named(name, m.Who.Name)!)).ToList();
        return files[0] with { Others = files.Skip(1).ToList(), Places = PlacesIn(motions) };
    }

    internal static IReadOnlyList<string> PlacesIn(IEnumerable<(Motion Motion, Member Who)> motions) => motions.Where(m => m.Who.Name.Length > 0)
        .Select(m => $"{m.Motion.Name}. {RobloxAnimation.PlaceInWords(m.Who.Place)}").ToList();

    private ExportedFile Export(Motion motion, string? path, string name)
    {
        path ??= name + (motion.Travel is null ? "" : RobloxTravel.InPlaceEnd) + RobloxAnimation.Ending;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        RobloxAnimation.Write(path, motion);
        if (motion.Travel is null) return new ExportedFile(path, motion.Body.Name, [this]) { Joints = Project.JointsOf([motion]) };
        var travel = Path.ChangeExtension(path, null);
        travel = (travel.EndsWith(RobloxTravel.InPlaceEnd) ? travel[..^RobloxTravel.InPlaceEnd.Length] : travel) + RobloxTravel.FileEnd + RobloxAnimation.Ending;
        RobloxTravel.Write(travel, [motion]);
        return new ExportedFile(path, motion.Body.Name, [this], travel) { Joints = Project.JointsOf([motion]) };
    }

    internal IReadOnlyList<(Motion Motion, Member Who)> ToRobloxMotions(Library library, int? version, bool loops, bool inPlace = false)
    {
        var layering = ReadLayering();
        var whole = Play(library, version);
        var used = whole.Only(layering.Parts);
        return whole.Body.Everyone.Select(m => (Take: used.Alone(m), Who: m)).Where(t => t.Take.Used is not { Count: 0 }).Select(t => (ToRobloxMotion(library, whole, t.Take, layering, loops, inPlace), t.Who)).ToList();
    }

    private Motion ToRobloxMotion(Library library, Take whole, Take take, Layering layering, bool loops, bool inPlace)
    {
        var travel = inPlace ? Travel.Of(take) : null;
        take = travel?.InPlace ?? take;
        var name = Description.Name + (take.Shown is { Name.Length: > 0 } member ? $" {member.Name}" : "");
        if (travel is not null) name = RobloxTravel.NameInPlace(name);
        return Motion.Of(take with { Body = library.WithRobloxFrames(take.Body) }, name, loops, whole) with { Travel = travel?.Travel, Layer = layering.Layer };
    }

    public Animation ReadAsAnimation(Library library, int? version = null)
    {
        var from = version ?? LatestVersion;
        return ReadVersion(from) ?? (Description.From is null ? EmptyAnimation(library) : Animation.From(Play(library, from)));
    }

    public Animation StartDraft(Library library, int? version = null, double? length = null)
    {
        var animation = ReadAsAnimation(library, version);
        return KeepDraft(library, length is { } wanted ? animation.WithLength(wanted, Project.Gravity) : animation);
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

    public int GoBackTo(Library library, int version) => SaveVersion(library, ReadPrecisely(library, version), User, $"Back to version {version}");

    public Animation ReadPrecisely(Library library, int version) =>
        ReadVersion(version) ?? (Description.From is null ? EmptyAnimation(library) : Animation.From(Play(library, version), 0.5, 80));

    public int SaveTuned(Library library, Animation animation, int from, IReadOnlyList<string> changes)
    {
        var words = string.Join(", then ", changes);
        return SaveVersion(library, animation, User, (from == LatestVersion ? "" : $"From version {from}: ") + words[..1].ToUpperInvariant() + words[1..]);
    }

    public IReadOnlyList<string> WishesInWords()
    {
        var byUser = FindVersions().Reverse().Select(v => (Number: v, Animation: ReadVersion(v))).FirstOrDefault(v => v.Animation?.By == User);
        var said = new List<string>();
        if (Description.LengthInWords(byUser.Animation?.Length) is { } length) said.Add(length);
        if (ReadLayering() is { IsUsual: false } layering)
            said.Add($"Layers: {layering.InWords}. {(layering.Parts is null ? "" : "Poses of other parts have no effect. ")}{(layering.ByAi ? "You may change that" : "The user set that, keep it")}.");
        if (byUser.Animation is { } made) said.Add($"The user made version {byUser.Number} without you: {made.Changes}. Keep that unless a comment asks for something else.");
        return said;
    }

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

    private Rig ChooseBody(Library library) => BodyWith(library, ReadObjects());

    public Rig BodyWith(Library library, PlacedObjects placed) => placed.On(BodiesWith(library, ReadCharacters()), library.ObjectCalled);

    private Rig BodiesWith(Library library, Characters characters) => characters.With(library.BodyCalled(Description.Body), library.BodyCalled) with { Gravity = Project.Gravity };

    public Characters ReadCharacters() => File.Exists(CharactersPath) ? ProjectFiles.Read<Characters>(CharactersPath) : Characters.None;

    public Characters ChangeCharacters(Library library, Func<Characters, Characters> change) => ProjectFiles.Alone(CharactersPath, () =>
    {
        var before = ReadCharacters();
        var changed = change(before);
        var objects = ReadObjects();
        var after = BodiesWith(library, changed);
        if (objects.Objects.FirstOrDefault(o => !after.Parts.ContainsKey(o.Limb)) is { } held) throw new ProjectProblem($"{held.InWords} is still there. Remove it first.");
        if (before.Others.Any(c => changed.Others.All(n => n.Id != c.Id || n.Name != c.Name || n.Body != c.Body)))
            KeepVersionsPlaying(objects.On(BodiesWith(library, before), library.ObjectCalled), objects.On(after, library.ObjectCalled), string.Join(", ", before.Others.Where(c => changed.Others.All(n => n.Id != c.Id)).Select(c => c.Name)));
        ProjectFiles.Write(CharactersPath, changed);
        return changed;
    });

    private string CharactersPath => Path.Combine(Folder, "characters.json");

    public PlacedObjects ReadObjects() => File.Exists(ObjectsPath) ? ProjectFiles.Read<PlacedObjects>(ObjectsPath) : PlacedObjects.None;

    public PlacedObjects ChangeObjects(Library library, Func<PlacedObjects, PlacedObjects> change) => ProjectFiles.Alone(ObjectsPath, () =>
    {
        var plain = BodiesWith(library, ReadCharacters());
        var before = ReadObjects().Named(plain, library.ObjectCalled);
        var changed = change(before);
        BodyWith(library, changed);
        changed = changed.Named(plain, library.ObjectCalled, before);
        var (was, now) = (BodyWith(library, before), BodyWith(library, changed));
        if (!was.Objects.Select(o => (o.Id, o.Name, o.Model, o.Limb)).SequenceEqual(now.Objects.Select(o => (o.Id, o.Name, o.Model, o.Limb)))) KeepVersionsPlaying(was, now);
        ProjectFiles.Write(ObjectsPath, changed);
        return changed;
    });

    public PlacedObjects SwapObject(Library library, int id, string name) =>
        ChangeObjects(library, o => o.Swap(id, name, library.ObjectCalled));

    private void KeepVersionsPlaying(Rig before, Rig after, string? goes = null)
    {
        foreach (var version in FindVersions().Reverse())
            if (ReadVersion(version) is { } animation && animation.ProblemWith(after) is { } problem && animation.ProblemWith(before) is null)
                throw new ProjectProblem(goes is { Length: > 0 } ? $"Version {version} uses {goes}, it cannot be removed." : before.Objects.FirstOrDefault(o => after.Objects.All(n => n.Id != o.Id)) is { } gone
                    ? $"Version {version} uses {gone.Name}. Swap it instead of removing it." : $"Version {version} would no longer play. {problem}");
    }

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
        return (Comparison.Draw(take, reference, theirs, likeness, ours, target.AllParts), Comparison.InWords(reference, likeness, ours));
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

    public IReadOnlyDictionary<int, VersionCost> ReadCosts()
    {
        try
        {
            return File.Exists(CostsPath) ? ProjectFiles.Read<Dictionary<int, VersionCost>>(CostsPath) : [];
        }
        catch (ProjectProblem)
        {
            return new Dictionary<int, VersionCost>();
        }
    }

    internal void AddCosts(IEnumerable<int> versions, VersionCost cost) => ProjectFiles.Alone(CostsPath, () =>
    {
        var costs = File.Exists(CostsPath) ? ProjectFiles.Read<Dictionary<int, VersionCost>>(CostsPath) : [];
        foreach (var version in versions) costs[version] = cost;
        ProjectFiles.Write(CostsPath, costs);
        return costs;
    });

    private string CostsPath => Path.Combine(Folder, "costs.json");

    public Layering ReadLayering() => File.Exists(LayeringPath) ? ProjectFiles.Read<Layering>(LayeringPath) : Layering.None;

    public Layering ChangeLayering(Library library, Func<Layering, Layering> change, bool byAi) => ProjectFiles.Alone(LayeringPath, () =>
    {
        var before = ReadLayering();
        if (byAi && !before.ByAi) throw new ProjectProblem($"The user set the layers of {Description.Name} ({before.InWords}). Keep them, or suggest a change in a reply.");
        var changed = change(before) with { ByAi = byAi };
        var known = BodiesWith(library, ReadCharacters()).Joints.Select(j => j.Part).ToList();
        if (changed.Parts?.FirstOrDefault(p => !known.Contains(p)) is { } strange) throw new ProjectProblem($"The body has no part \"{strange}\". It has: {string.Join(", ", known)}.");
        if (changed.Layer is < Layering.Lowest or > Layering.Highest) throw new ProjectProblem($"The layer must be from {Layering.Lowest} to {Layering.Highest}.");
        if (changed.Over is not null)
        {
            if (changed.Parts is null) throw new ProjectProblem("A move that uses the whole body hides the one underneath. Choose its parts first.");
            if (Underneath(changed.Over) is not { } under || !MovesBelow(library).Any(m => m.Folder == under.Folder))
                throw new ProjectProblem($"{Description.Name} cannot be shown over \"{changed.Over}\". It works for: {string.Join(", ", MovesBelow(library).Select(m => Path.GetFileName(m.Folder)))}.");
        }
        ProjectFiles.Write(LayeringPath, changed);
        return changed;
    });

    public void LetTheAiChooseLayers() => ProjectFiles.Alone(LayeringPath, () =>
    {
        var changed = ReadLayering() with { ByAi = true };
        ProjectFiles.Write(LayeringPath, changed);
        return changed;
    });

    public DateTime LayeringChanged => File.GetLastWriteTimeUtc(LayeringPath);

    public IReadOnlyList<Move> MovesBelow(Library library)
    {
        string Joints(string body) => string.Join("|", library.BodyCalled(body).Joints.Select(j => $"{j.Parent}>{j.Part}").Order(StringComparer.Ordinal));
        var own = Joints(Description.Body);
        return Project.ReadMoves().Where(m => m.Folder != Folder && library.Bodies.Any(b => b.Name == m.Description.Body) && Joints(m.Description.Body) == own).ToList();
    }

    public Take Layered(Library library, Take take, Func<double>? passed = null)
    {
        var layering = ReadLayering();
        var only = take.Only(layering.Parts);
        return layering.Over is { } over && Underneath(over) is { } under ? only.Over(under.Play(library).Only(under.ReadLayering().Parts), passed) : only;
    }

    private Move? Underneath(string name) => Project.FindMoves().FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } folder ? Open(Project, folder) : null;

    private string LayeringPath => Path.Combine(Folder, "layers.json");

    public Notes ReadNotes() => File.Exists(NotesPath) ? ProjectFiles.Read<Notes>(NotesPath) : Notes.Empty;

    public Notes ChangeNotes(Func<Notes, Notes> change) => ProjectFiles.Alone(NotesPath, () =>
    {
        var changed = change(ReadNotes());
        ProjectFiles.Write(NotesPath, changed);
        return changed;
    });
}
