namespace Questi.Core;

public sealed record Library(
    string Folder, IReadOnlyList<Rig> Bodies, IReadOnlyList<Rig> Skeletons, IReadOnlyList<HeldObject> Objects,
    JointLimits Limits, IReadOnlyList<string> Problems)
{
    private const string SkeletonsFolder = "skeletons";

    public string ProjectsFolder => Path.Combine(Folder, "projects");

    public PresetShelf Presets => new(Path.Combine(Folder, "presets"));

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

    public void Delete(Project project)
    {
        if (!Project.IsProject(project.Folder)) throw new ProjectProblem($"There is no Questi project in {project.Folder}.");
        Trash.Take(project.Folder);
        if (!File.Exists(ElsewherePath)) return;
        ProjectFiles.Alone(ElsewherePath, () =>
        {
            ProjectFiles.Write(ElsewherePath, ReadElsewhere().Where(f => !f.Equals(project.Folder, StringComparison.OrdinalIgnoreCase)).ToList());
            return true;
        });
    }

    public IReadOnlyList<string> UsersOf(string name)
    {
        var users = new List<string>();
        foreach (var folder in FindProjects())
        {
            var project = Project.Open(folder);
            users.AddRange(project.ReadMoves().Where(m => m.ReadObjects().Objects.Any(o => o.Object == name)).Select(m => $"{m.Description.Name} in {project.Description.Name}"));
        }
        users.AddRange(Presets.Read().Where(p => p.Fits.Any(f => f.Objects.Any(o => o.Object == name))).Select(p => $"the preset {p.Name}"));
        return users;
    }

    public void Delete(HeldObject model)
    {
        if (UsersOf(model.Name).Count > 0) throw new ProjectProblem($"{model.Name} is still used.");
        var file = model.Source ?? throw new ProjectProblem($"{model.Name} has no file.");
        foreach (var path in new[] { file, Path.ChangeExtension(file, ObjectModel.SettingsEnding), Setup.PathFor(file) }.Where(File.Exists)) Trash.Take(path);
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
        var bodies = ReadAll(Path.Combine(folder, "rigs"), [".json", ".glb", ".rbxm", ".rbxmx"], path => WithSetup(LoadBody(path), problems), problems);
        var skeletons = ReadAll(Path.Combine(folder, SkeletonsFolder), [".json"], path => WithSetup(Rig.Load(path) with { Source = path }, problems), problems);
        var limits = ReadAll(Path.Combine(folder, "limits"), [".json"], JointLimits.Load, problems).FirstOrDefault() ?? JointLimits.None;
        (bodies, skeletons) = (WithLimits(bodies), WithLimits(skeletons));
        if (bodies.Count == 0) bodies = skeletons;
        var library = new Library(folder, bodies, skeletons, ReadObjects(folder, problems), limits, problems);
        library.Presets.Read(problems);
        return library;

        List<Rig> WithLimits(List<Rig> rigs) => rigs.Select(r => r with { Limits = limits }).ToList();
    }

    private static List<HeldObject> ReadObjects(string folder, List<string> problems) => ReadAll(Path.Combine(folder, "objects"), [".json", ObjectModel.Ending],
        path => (Path.GetExtension(path).Equals(ObjectModel.Ending, StringComparison.OrdinalIgnoreCase) ? ObjectModel.Load(path) : HeldObject.Load(path)) with
        {
            Source = path, Setup = ReadSetup(path, problems),
        }, problems);

    public Library WithFreshObjects() => this with { Objects = ReadObjects(Folder, []) };

    public Library SaveSetup(Rig body, Setup setup)
    {
        CheckSetup(setup);
        setup.Trimmed().Write(body.Source ?? throw new ProjectProblem($"{body.Name} has no file."));
        return this with { Bodies = Bodies.Select(Fresh).ToList(), Skeletons = Skeletons.Select(Fresh).ToList() };

        static Rig Fresh(Rig rig) => WithSetup(rig, []);
    }

    public Library SaveSetup(HeldObject model, Setup setup)
    {
        CheckSetup(setup);
        setup.Trimmed().Write(model.Source ?? throw new ProjectProblem($"{model.Name} has no file."));
        return WithFreshObjects();
    }

    public static void CheckSetup(Setup setup)
    {
        if (setup.Points.Any(p => string.IsNullOrWhiteSpace(p.Name))) throw new ProjectProblem("Every point needs a name.");
        if (setup.Points.GroupBy(p => p.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ProjectProblem($"Two points are called \"{twice.Key}\".");
    }

    private static Rig WithSetup(Rig body, List<string> problems) => body.Source is not { } file ? body
        : body with { Setup = ReadSetup(file, problems).Only(body.Joints.Select(j => j.Part).Append(body.Root).ToHashSet()) };

    private static Setup ReadSetup(string file, List<string> problems)
    {
        try
        {
            return Setup.Read(file);
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            problems.Add(problem.Message);
            return Setup.None;
        }
    }

    public string ImportObject(string file)
    {
        if (!Path.GetExtension(file).Equals(ObjectModel.Ending, StringComparison.OrdinalIgnoreCase))
            throw new ProjectProblem("Only .glb files can be read. In Blender: File, Export, glTF 2.0, format glTF Binary.");
        try
        {
            ObjectModel.Load(file);
        }
        catch (Exception problem) when (problem is not (IOException or UnauthorizedAccessException) || problem is InvalidDataException)
        {
            throw new ProjectProblem($"{Path.GetFileName(file)} cannot be used. {problem.Message}");
        }
        var folder = Path.Combine(Folder, "objects");
        Directory.CreateDirectory(folder);
        var wanted = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Trim();
        wanted = wanted.Length == 0 ? "Object" : char.ToUpperInvariant(wanted[0]) + wanted[1..];
        for (var number = 1; ; number++)
        {
            var name = number == 1 ? wanted : $"{wanted} {number}";
            var copy = Path.Combine(folder, name + ObjectModel.Ending);
            if (File.Exists(copy) || Objects.Any(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            File.Copy(file, copy);
            return name;
        }
    }

    public Rig BodyCalled(string name) => Bodies.Concat(Skeletons).FirstOrDefault(b => b.Name == name)
        ?? throw new ProjectProblem($"The move uses the body \"{name}\", which is not in Questi.");

    public HeldObject ObjectCalled(string name) => Objects.FirstOrDefault(o => o.Name == name)
        ?? throw new ProjectProblem($"The object \"{name}\" is not in Questi.");

    public void RenamePreset(string from, string to)
    {
        Presets.Rename(from, to);
        foreach (var folder in FindProjects())
        {
            try
            {
                if (Project.Open(folder) is { Description.Preset: { } used } project && Project.FolderNameFor(used) == Project.FolderNameFor(from)) project.WithPreset(to.Trim());
            }
            catch (ProjectProblem)
            {
            }
        }
    }

    public Rig BodyFor(RobloxClip clip, Rig? wanted = null)
    {
        int Fitting(Rig body) => clip.Parts.Count(body.Joints.Select(j => j.Part).Contains);
        var most = Bodies.Max(Fitting);
        if (most * 2 < clip.Parts.Count()) throw new ProjectProblem($"No body in Questi fits {clip.Name}. It moves: {string.Join(", ", clip.Parts)}.");
        return wanted is not null && Fitting(wanted) == most ? wanted : Bodies.First(b => Fitting(b) == most);
    }

    public Rig WithRobloxFrames(Rig body)
    {
        static bool IsTurned(Joint joint) => joint.Frame != System.Numerics.Quaternion.Identity;
        if (body.Joints.Any(IsTurned)) return body;
        var twin = Skeletons.FirstOrDefault(b => b.Joints.Any(IsTurned) && b.Joints.Select(j => j.Part).ToHashSet().SetEquals(body.Joints.Select(j => j.Part)));
        return twin is null ? body : body with { Joints = body.Joints.Select(j => j with { Frame = twin.Joints.First(t => t.Part == j.Part).Frame }).ToList() };
    }

    private static Rig LoadBody(string path)
    {
        var note = Path.ChangeExtension(path, ".note.txt");
        var body = Rig.Load(path) with { Source = path };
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
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, SkeletonsFolder))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The skeletons folder was not found next to or above the program.");
    }
}
