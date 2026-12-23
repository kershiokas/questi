namespace Questi.Core;

public sealed record ProjectDescription(string Name, string Goal);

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

    public string MovesFolder => Path.Combine(Folder, "moves");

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

    public IReadOnlyList<string> FindMoves() => !Directory.Exists(MovesFolder) ? []
        : Directory.EnumerateDirectories(MovesFolder).Where(Move.IsMove).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<Move> ReadMoves() => FindMoves().Select(f => Move.Open(this, f)).ToList();

    public string FreeMoveName(string name)
    {
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? name : $"{name} {number}";
            if (!Directory.Exists(Path.Combine(MovesFolder, FolderNameFor(candidate)))) return candidate;
        }
    }

    public PlacedObject? LastPlaced(Library library, string name, string? limb = null) => ReadMoves()
        .OrderByDescending(m => m.ObjectsChanged)
        .SelectMany(m => m.ReadObjects(library).Objects.Reverse())
        .FirstOrDefault(o => o.Object == name && (limb is null || o.Limb == limb));

    public Move AddMove(MoveDescription description)
    {
        var folder = FolderNameFor(description.Name);
        if (folder.Length == 0) throw new ProjectProblem("The move needs a name with at least one letter or number.");
        return Move.Create(this, Path.Combine(MovesFolder, folder), description);
    }

    public (int Comments, int Moves) SendDrafts()
    {
        var moves = ReadMoves();
        var round = moves.SelectMany(m => m.ReadNotes().Comments).Select(c => c.Round).DefaultIfEmpty(0).Max() + 1;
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
