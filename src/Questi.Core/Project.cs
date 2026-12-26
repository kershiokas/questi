using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record ProjectDescription(string Name, string Goal, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Gravity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Preset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Body = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Engine = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Meters = null)
{
    public const double UsualGravity = 196.2;

    public ProjectDescription In(Units units) => this with { Engine = units.Engine, Meters = units.Meters, Gravity = units.Gravity };
}

public sealed record ExportedFile(string Path, string Body, IReadOnlyList<Move> Moves, string? Travel = null)
{
    public IReadOnlyList<string> Joints { get; init; } = [];

    public string? Warning { get; init; }

    public IReadOnlyList<string> Speeds { get; init; } = [];

    public IReadOnlyList<string> Jumps { get; init; } = [];

    public IReadOnlyList<ExportedFile> Others { get; init; } = [];

    public IReadOnlyList<string> Places { get; init; } = [];
}

public sealed class Project
{
    private const string DescriptionFile = "project.json";
    private const string ReferencesFile = "references.json";
    private const double FirstStretch = 10;
    private const int FirstFrames = 8;

    private Project(string folder, ProjectDescription description)
    {
        Folder = folder;
        Description = description;
    }

    public string Folder { get; }

    public ProjectDescription Description { get; }

    public double Gravity => Description.Gravity ?? ProjectDescription.UsualGravity;

    public Units? Units => Description.Meters is { } meters ? new Units(Description.Engine, meters, Gravity) : null;

    public string MovesFolder => Path.Combine(Folder, "moves");

    public string ExportsFolder => Path.Combine(Folder, "exports");

    private string ReferencesPath => Path.Combine(Folder, ReferencesFile);

    public static bool IsProject(string folder) => File.Exists(Path.Combine(folder, DescriptionFile));

    public static string FolderNameFor(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        return string.Concat(name.Trim().Select(c => bad.Contains(c) ? '_' : char.IsWhiteSpace(c) ? '_' : c)).Trim('.', '_').ToLowerInvariant();
    }

    public static Project Create(string folder, ProjectDescription description)
    {
        if (string.IsNullOrWhiteSpace(description.Name)) throw new ProjectProblem("The project needs a name.");
        folder = Path.GetFullPath(folder);
        if (IsProject(folder)) throw new ProjectProblem($"There is already a project in {folder}.");
        NeedEmpty(folder);
        Directory.CreateDirectory(folder);
        ProjectFiles.Write(Path.Combine(folder, DescriptionFile), description);
        return new Project(folder, description);
    }

    public static Project Open(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!IsProject(folder)) throw new ProjectProblem($"There is no Questi project in {folder}.");
        return new Project(folder, ProjectFiles.Read<ProjectDescription>(Path.Combine(folder, DescriptionFile)));
    }

    public Project WithUnits(Units units) => Described(d => d.In(units.Checked()));

    public Project WithPreset(string? preset) => Described(d => d with { Preset = preset });

    public Project WithBody(Library library, string? body) => body is null || library.Bodies.Any(b => b.Name == body)
        ? Described(d => d with { Body = body })
        : throw new ProjectProblem($"The body \"{body}\" is not in Questi.");

    private Project Described(Func<ProjectDescription, ProjectDescription> change)
    {
        var changed = change(Open(Folder).Description);
        ProjectFiles.Write(Path.Combine(Folder, DescriptionFile), changed);
        return new Project(Folder, changed);
    }

    public IReadOnlyList<string> FindMoves() => !Directory.Exists(MovesFolder) ? []
        : Directory.EnumerateDirectories(MovesFolder).Where(Move.IsMove).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<Move> ReadMoves() => FindMoves().Select(f => Move.Open(this, f)).ToList();

    public IReadOnlyList<(Move Move, int Depth)> ReadMoveTree()
    {
        var moves = ReadMoves();
        var bases = moves.ToDictionary(m => m.Folder, BaseFolder);
        var (sorted, seen) = (new List<(Move, int)>(), new HashSet<string>());
        foreach (var move in moves.Where(m => bases[m.Folder] is not { } below || !bases.ContainsKey(below))) Add(move, 0);
        foreach (var move in moves) Add(move, 0);
        return sorted;

        void Add(Move move, int depth)
        {
            if (!seen.Add(move.Folder)) return;
            sorted.Add((move, depth));
            foreach (var above in moves.Where(m => bases[m.Folder] == move.Folder)) Add(above, depth + 1);
        }

        static string? BaseFolder(Move move)
        {
            try
            {
                return move.Base?.Folder;
            }
            catch (ProjectProblem)
            {
                return null;
            }
        }
    }

    public IReadOnlyDictionary<string, int> LatestVersions() => ReadMoves().ToDictionary(m => m.Folder, m => m.LatestVersion);

    public void AddCosts(IReadOnlyDictionary<string, int> before, string by, AiUsage usage, TimeSpan took)
    {
        var made = ReadMoves().Select(m => (Move: m, Versions: m.FindVersions()
            .Where(v => v > before.GetValueOrDefault(m.Folder, Move.FirstVersion) && m.ReadVersion(v)?.By == by).ToList())).Where(m => m.Versions.Count > 0).ToList();
        var cost = new VersionCost(usage.Read, usage.ReadAgain, usage.Written, Math.Round(took.TotalSeconds, 1), made.Sum(m => m.Versions.Count));
        foreach (var (move, versions) in made) move.AddCosts(versions, cost);
    }

    public string FreeMoveName(string name)
    {
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? name : $"{name} {number}";
            if (!Directory.Exists(Path.Combine(MovesFolder, FolderNameFor(candidate)))) return candidate;
        }
    }

    public PlacedObject? LastPlaced(string name, string limb) => ReadMoves()
        .OrderByDescending(m => m.ObjectsChanged)
        .SelectMany(m => m.ReadObjects().Objects.Reverse())
        .FirstOrDefault(o => o.Object == name && o.Limb == limb);

    public Move AddMove(MoveDescription description)
    {
        var folder = FolderNameFor(description.Name);
        if (folder.Length == 0) throw new ProjectProblem("The move needs a name with at least one letter or number.");
        return Move.Create(this, Path.Combine(MovesFolder, folder), description);
    }

    public Move AddMove(Library library, MoveDescription description)
    {
        var body = library.BodyCalled(description.Body);
        var move = AddMove(description);
        var start = library.Presets.Find(Open(Folder).Description.Preset)?.FitFor(body);
        if (start is not null && start.Objects.All(o => library.Objects.Any(m => m.Name == o.Object))) move.ChangeObjects(library, o => o.With(start.Objects));
        return move;
    }

    public Move Import(Library library, RobloxClip clip, Rig body, string file, string? name = null, string goal = "")
    {
        name = FreeMoveName(name ?? clip.Name);
        var take = clip.Play(name, RobloxFrames.On(body));
        return Move.Create(this, Path.Combine(MovesFolder, FolderNameFor(name)),
            new MoveDescription(name, goal, Path.GetFileName(file), body.Name, clip.Length),
            folder => RobloxAnimation.Write(Move.ImportIn(folder), Motion.Of(take, name)));
    }

    public Rig? UsualBody(Library library) => Description.Body is { } main
        ? library.Bodies.FirstOrDefault(b => b.Name == main) ?? throw new ProjectProblem($"The main body \"{main}\" of {Description.Name} is not in Questi. Import it or choose another one.")
        : LastBody(library) ?? (library.Bodies.Count == 1 ? library.Bodies[0] : null);

    private Rig? LastBody(Library library)
    {
        var last = ReadMoves().OrderBy(m => Directory.GetCreationTimeUtc(m.Folder)).LastOrDefault()?.Description.Body;
        return library.Bodies.FirstOrDefault(b => b.Name == last);
    }

    public (int Comments, int Moves) SendDrafts()
    {
        var moves = ReadMoves();
        var round = NextRound(moves);
        var (comments, touched) = (0, 0);
        foreach (var move in moves)
        {
            var sending = 0;
            if (move.ReadNotes().Drafts == 0) continue;
            move.ChangeNotes(notes =>
            {
                sending = notes.Drafts;
                return sending == 0 ? notes : notes.Send(round);
            });
            comments += sending;
            touched += sending > 0 ? 1 : 0;
        }
        return comments > 0 ? (comments, touched) : throw new ProjectProblem("There is nothing new to send.");
    }

    public int SendGoals()
    {
        var moves = ReadMoves();
        var round = NextRound(moves);
        var sent = 0;
        foreach (var move in moves.Where(m => m.GoalToSend(m.ReadNotes()) is not null))
        {
            move.ChangeNotes(notes =>
            {
                if (move.GoalToSend(notes) is not { } goal) return notes;
                sent++;
                return notes.Add(Target.Everything, goal, Move.FirstVersion).Send(round);
            });
        }
        return sent > 0 ? sent : throw new ProjectProblem("There is no goal to send.");
    }

    private static int NextRound(IReadOnlyList<Move> moves) => moves.SelectMany(m => m.ReadNotes().Comments).Select(c => c.Round).DefaultIfEmpty(0).Max() + 1;

    public IReadOnlyList<ExportedFile> ExportToRoblox(Library library, IReadOnlyList<Move> moves, bool loops = false, bool inPlace = false, bool merge = false)
    {
        if (moves.Count == 0) throw new ProjectProblem("There is no move to export.");
        var kinds = moves.SelectMany(m => m.ToRobloxMotions(library, null, loops, inPlace, merge).Select(o => (Move: m, o.Motion, o.Who)))
            .GroupBy(m => string.Join("|", m.Motion.Body.Joints.Select(j => $"{j.Parent}>{j.Part}").Order(StringComparer.Ordinal))).ToList();
        Directory.CreateDirectory(ExportsFolder);
        var name = $"{Path.GetFileName(Folder)}_moves{(merge && moves.Any(m => m.CanMerge()) ? "_merged" : "")}";
        return kinds.Select(kind =>
        {
            var body = kind.First().Motion.Body.Name;
            var motions = kind.Select(m => m.Motion).ToList();
            var travels = motions.Any(m => m.Travel is not null);
            var start = Path.Combine(ExportsFolder, kinds.Count == 1 ? name : $"{name}_{FolderNameFor(body)}");
            var path = start + (travels ? RobloxTravel.InPlaceEnd : "") + RobloxAnimation.Ending;
            var travel = travels ? start + RobloxTravel.FileEnd + RobloxAnimation.Ending : null;
            RobloxAnimation.Write(path, motions);
            if (travel is not null) RobloxTravel.Write(travel, motions);
            return new ExportedFile(path, body, kind.Select(m => m.Move).DistinctBy(m => m.Folder).ToList(), travel) { Joints = JointsOf(motions), Places = Move.PlacesIn(kind.Select(m => (m.Motion, m.Who))), Warning = RobloxKind.WarningFor(motions.Select(m => m.Body)), Jumps = Move.JumpsIn(motions), Speeds = Move.SpeedsIn(motions) };
        }).ToList();
    }

    internal static IReadOnlyList<string> JointsOf(IEnumerable<Motion> motions) => motions.SelectMany(m => m.Objects).Select(RobloxAnimation.JointInWords).Distinct().ToList();

    internal static void NeedEmpty(string folder)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new ProjectProblem($"{folder} is not empty. Choose another name or place.");
    }

    public string ReferenceFolder(int id) => Path.Combine(Folder, "refs", id.ToString());

    public string WallOf(int id) => Path.Combine(ReferenceFolder(id), "wall.png");

    public ReferenceBook ReadReferences() => File.Exists(ReferencesPath) ? ProjectFiles.Read<ReferenceBook>(ReferencesPath) : ReferenceBook.Empty;

    public ReferenceBook ChangeReferences(Func<ReferenceBook, ReferenceBook> change) => ProjectFiles.Alone(ReferencesPath, () =>
    {
        var changed = change(ReadReferences());
        ProjectFiles.Write(ReferencesPath, changed);
        return changed;
    });

    public FrameSource OpenSource(Reference reference) =>
        FrameSource.Open(reference.Files.Select(f => Path.Combine(ReferenceFolder(reference.Id), f)).ToList());

    public Reference AddReference(IReadOnlyList<string> files, string name)
    {
        var kind = FrameSource.KindOf(files);
        var ordered = files.Order(StringComparer.OrdinalIgnoreCase).ToList();
        var source = FrameSource.Open(ordered);
        var to = kind == ReferenceKind.Pictures ? source.LastMoment : source.Snap(Math.Min(source.LastMoment, FirstStretch));
        var frames = source.PickFrames(0, to, Crop.Whole, FirstFrames, false);
        Reference? added = null;
        ChangeReferences(book =>
        {
            var folder = ReferenceFolder(book.NextId);
            Directory.CreateDirectory(folder);
            var copies = ordered.Select((file, i) =>
                (ordered.Count > 1 ? $"{i + 1:000}_" : "") + "source" + Path.GetExtension(file).ToLowerInvariant()).ToList();
            for (var i = 0; i < ordered.Count; i++) File.Copy(ordered[i], Path.Combine(folder, copies[i]), true);
            added = new Reference(book.NextId, name.Trim(), "", kind, copies, source.Length, source.Rate, source.Width, source.Height, 0, to, Crop.Whole, frames);
            return new ReferenceBook(book.NextId + 1, [.. book.References, added]);
        });
        DrawWall(added!, source);
        return added!;
    }

    public Reference CopyReference(Project other, int id)
    {
        var original = other.ReadReferences().Find(id);
        Reference? copy = null;
        ChangeReferences(book =>
        {
            var folder = ReferenceFolder(book.NextId);
            Directory.CreateDirectory(folder);
            foreach (var file in original.Files) File.Copy(Path.Combine(other.ReferenceFolder(id), file), Path.Combine(folder, file), true);
            copy = original with { Id = book.NextId };
            return new ReferenceBook(book.NextId + 1, [.. book.References, copy]);
        });
        DrawWall(copy!, OpenSource(copy!));
        return copy!;
    }

    public void DrawWall(Reference reference, FrameSource source) =>
        Wall.Draw(source.Read(reference.Frames), reference.Frames.Select(reference.FrameInWords).ToList(), reference.Crop).SavePng(WallOf(reference.Id));
}
