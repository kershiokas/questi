namespace Questi.Core;

public sealed partial record Library(
    string Folder, IReadOnlyList<Rig> Bodies, IReadOnlyList<Rig> Skeletons, IReadOnlyList<HeldObject> Objects,
    IReadOnlyList<ReadyLimits> ReadyLimits, IReadOnlyList<string> Problems)
{
    private const string PosesFolder = "poses";
    private const string SkeletonsFolder = "skeletons";
    private const string LimitsFolder = "limits";

    public string ProjectsFolder => Path.Combine(Folder, "projects");

    public IReadOnlyList<Engine> Engines => Engine.ReadAll(Folder);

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

    public Units? LastUnits
    {
        get
        {
            foreach (var folder in FindProjects().OrderByDescending(Directory.GetCreationTimeUtc))
            {
                try
                {
                    if (Project.Open(folder).Units is { } units) return units;
                }
                catch (ProjectProblem)
                {
                }
            }
            return null;
        }
    }

    public Project AddProject(string name, string goal, string? body, Units units)
    {
        if (Project.FolderNameFor(name).Length == 0) throw new ProjectProblem("The project needs a name.");
        var main = body is null ? null : BodyCalled(body).Name;
        return Project.Create(Path.Combine(ProjectsFolder, Project.FolderNameFor(name)), new ProjectDescription(name.Trim(), goal.Trim(), Body: main).In(units));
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
        var limits = ReadAll(Path.Combine(folder, LimitsFolder), [".json"], Core.ReadyLimits.Load, problems);
        var poses = ReadAll(Path.Combine(folder, PosesFolder), [".json"], Core.ReadyPoses.Load, problems);
        var bodies = ReadBodies(folder, limits, poses, problems);
        var skeletons = ReadAll(Path.Combine(folder, SkeletonsFolder), [".json"], path => WithSetup(Rig.Load(path) with { Source = path }, limits, poses, problems), problems);
        var library = new Library(folder, bodies, skeletons, ReadObjects(folder, problems), limits, problems) { ReadyPoses = poses };
        library.Presets.Read(problems);
        return library;
    }

    private static List<HeldObject> ReadObjects(string folder, List<string> problems) => ReadAll(Path.Combine(folder, "objects"), [".json", ObjectModel.Ending],
        path => (Path.GetExtension(path).Equals(ObjectModel.Ending, StringComparison.OrdinalIgnoreCase) ? ObjectModel.Load(path) : HeldObject.Load(path)) with
        {
            Source = path, Setup = ReadSetup(path, problems),
        }, problems);

    public Library WithFreshObjects() => this with { Objects = ReadObjects(Folder, []) };

    public Library SaveSetup(Rig body, Setup setup)
    {
        var file = body.Source ?? throw new ProjectProblem($"{body.Name} has no file.");
        return Store(file, ReferenceEquals(setup.Limits, body.Setup.Limits) ? setup with { Limits = Setup.Read(file).Limits } : setup);
    }

    private Library Store(string file, Setup setup)
    {
        CheckSetup(setup);
        setup.Trimmed().Write(file);
        return this with { Bodies = Bodies.Select(Fresh).ToList(), Skeletons = Skeletons.Select(Fresh).ToList() };

        Rig Fresh(Rig rig) => WithSetup(rig, ReadyLimits, ReadyPoses, []);
    }

    public IReadOnlyList<ReadyPoses> ReadyPoses { get; init; } = [];

    public Library SavePose(Rig body, string name, BodyPose pose)
    {
        Core.ReadyPoses.Add(BodyCalled(body.Name), name, pose);
        return WithFreshBodies();
    }

    public Library DeletePose(Rig body, string name)
    {
        Core.ReadyPoses.Remove(BodyCalled(body.Name), name);
        return WithFreshBodies();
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

    private static Rig WithSetup(Rig body, IReadOnlyList<ReadyLimits> ready, IReadOnlyList<ReadyPoses> poses, List<string> problems)
    {
        if (body.Source is not { } file) return body;
        var setup = ReadSetup(file, problems).Only(body.Joints.Select(j => j.Part).Append(body.Root).ToHashSet());
        var asInFile = body.AsInFile ?? body;
        var fitted = BodyFit.Fitted(asInFile, setup.Turn, setup.Scale ?? 1) with { Setup = setup, AsInFile = asInFile };
        var usual = LimitsOf(() => Core.ReadyLimits.For(fitted, ready));
        var old = LimitsOf(() => Core.ReadyLimits.For(fitted, ready.Where(r => r.ForOldVersions)));
        return fitted with { ReadyLimits = usual, LimitsOfOldVersions = old, Limits = setup.Limits is { } own ? LimitsOf(() => JointLimits.Of(fitted, own)) : usual, Poses = PosesOf(fitted) };

        IReadOnlyDictionary<string, BodyPose> PosesOf(Rig rig)
        {
            try
            {
                return Core.ReadyPoses.For(rig, poses);
            }
            catch (ProjectProblem problem)
            {
                problems.Add($"{body.Name}: {problem.Message}");
                return new Dictionary<string, BodyPose>();
            }
        }

        JointLimits LimitsOf(Func<JointLimits> read)
        {
            try
            {
                return read();
            }
            catch (ProjectProblem problem)
            {
                problems.Add($"{body.Name}: {problem.Message}");
                return JointLimits.None;
            }
        }
    }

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
        NeedBodies();
        var most = Bodies.Max(Fitting);
        if (most * 2 < clip.Parts.Count()) throw new ProjectProblem($"No body in Questi fits {clip.Name}. It moves: {string.Join(", ", clip.Parts)}.");
        return wanted is not null && Fitting(wanted) == most ? wanted : Bodies.First(b => Fitting(b) == most);
    }

    private static Rig LoadBody(string path)
    {
        var note = Path.ChangeExtension(path, ".note.txt");
        var body = LoadRig(path) with { Source = path };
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
        while (folder != null && !Directory.Exists(Path.Combine(folder.FullName, LimitsFolder))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The limits folder was not found next to or above the program.");
    }
}
