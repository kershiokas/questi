namespace Questi.Core;

public sealed record Library(
    string Folder, IReadOnlyList<Rig> Bodies, IReadOnlyList<HeldObject> Objects, IReadOnlyList<GameMove> Moves,
    JointLimits Limits, IReadOnlyList<string> Problems)
{
    public string ProjectsFolder => Path.Combine(Folder, "projects");

    public string Tool
    {
        get
        {
            var path = Path.Combine(Folder, "questi.cmd").Replace('\\', '/');
            return path.Contains(' ') ? $"\"{path}\"" : path;
        }
    }

    private string ElsewherePath => Path.Combine(ProjectsFolder, "elsewhere.json");

    public IReadOnlyList<string> FindProjects()
    {
        var here = Directory.Exists(ProjectsFolder) ? Directory.EnumerateDirectories(ProjectsFolder) : [];
        return here.Concat(ReadElsewhere()).Where(Project.IsProject)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Remember(Project project)
    {
        if (string.Equals(Path.GetDirectoryName(project.Folder), Path.GetFullPath(ProjectsFolder), StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(ProjectsFolder);
        ProjectFiles.Alone(ElsewherePath, () =>
        {
            var known = ReadElsewhere();
            if (!known.Contains(project.Folder, StringComparer.OrdinalIgnoreCase)) ProjectFiles.Write(ElsewherePath, known.Append(project.Folder).ToList());
            return true;
        });
    }

    public string FreeName(string parent, string name)
    {
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? name : $"{name} {number}";
            if (!Directory.Exists(Path.Combine(parent, Project.FolderNameFor(candidate)))) return candidate;
        }
    }

    private IReadOnlyList<string> ReadElsewhere() =>
        File.Exists(ElsewherePath) ? ProjectFiles.Read<List<string>>(ElsewherePath) : [];

    public static Library Load()
    {
        var folder = FindFolder();
        var problems = new List<string>();
        var bodies = ReadAll(Path.Combine(folder, "rigs"), [".json", ".glb"], LoadBody, problems);
        var gameBody = Path.Combine(folder, "library", "rig.json");
        if (File.Exists(gameBody)) bodies.Add(Rig.Load(gameBody) with { Name = "Game character" });
        var objects = ReadAll(Path.Combine(folder, "objects"), [".json"], HeldObject.Load, problems);
        var moves = new[] { "right_slash", "left_slash", "rising_slash" }
            .Select(name => Path.Combine(folder, "moves", name, "move.json"))
            .Where(File.Exists)
            .Select(path => GameMove.Load(path, Path.Combine(folder, "library", "clips")))
            .ToList();
        var limits = ReadAll(Path.Combine(folder, "limits"), [".json"], JointLimits.Load, problems);
        return new Library(folder, bodies, objects, moves, limits.FirstOrDefault() ?? JointLimits.None, problems);
    }

    public IReadOnlyList<(string Name, Rig Body)> WaysToHold(Rig body) => body.Props.Count > 0
        ? [("Its own gear", body)]
        : [.. Objects.Select(o => (o.Name, body with { Props = o.Props })), ("Nothing", body)];

    private static Rig LoadBody(string path)
    {
        var note = Path.ChangeExtension(path, ".note.txt");
        var body = Rig.Load(path);
        return File.Exists(note) ? body with { Note = File.ReadAllText(note).Trim() } : body;
    }

    private static List<T> ReadAll<T>(string folder, string[] endings, Func<string, T> read, List<string> problems)
    {
        var found = new List<T>();
        if (!Directory.Exists(folder)) return found;
        foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!endings.Contains(Path.GetExtension(path).ToLowerInvariant())) continue;
            try
            {
                found.Add(read(path));
            }
            catch (Exception problem)
            {
                problems.Add($"{Path.GetFileName(path)} was not loaded. {problem.Message}");
            }
        }
        return found;
    }

    private static string FindFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "rigs", "r15.json"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The rigs folder was not found next to or above the program.");
    }
}
