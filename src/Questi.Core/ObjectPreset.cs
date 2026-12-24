namespace Questi.Core;

public sealed record PresetFit(string Body, IReadOnlyList<PlacedObject> Objects);

public sealed record ObjectPreset(string Name, IReadOnlyList<PresetFit> Fits)
{
    public PresetFit? FitFor(Rig body) => Fits.FirstOrDefault(f => f.Body == body.Name && f.Objects.All(o => body.Parts.ContainsKey(o.Limb)));

    public string InWords => string.Join(", ", Fits[0].Objects.Select(o => o.Object).Distinct());

    internal ObjectPreset With(PresetFit fit) => Fits.Any(f => f.Body == fit.Body)
        ? this with { Fits = Fits.Select(f => f.Body == fit.Body ? fit : f).ToList() }
        : this with { Fits = [.. Fits, fit] };
}

public sealed class PresetShelf(string folder)
{
    private const string Ending = ".json";

    public IReadOnlyList<ObjectPreset> Read(List<string>? problems = null)
    {
        var found = new List<ObjectPreset>();
        if (!Directory.Exists(folder)) return found;
        foreach (var path in Directory.EnumerateFiles(folder, "*" + Ending).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                found.Add(ReadOne(path));
            }
            catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
            {
                problems?.Add(problem.Message);
            }
        }
        return found;
    }

    public ObjectPreset? Find(string? name) => name is not null && Has(name)
        ? Read().FirstOrDefault(p => Project.FolderNameFor(p.Name) == Project.FolderNameFor(name)) : null;

    public ObjectPreset Save(string name, Rig body, PlacedObjects placed)
    {
        if (Project.FolderNameFor(name).Length == 0) throw new ProjectProblem("The preset needs a name with at least one letter or number.");
        if (placed.Objects.All(o => body.WhoOf(o.Limb).Length > 0)) throw new ProjectProblem("There is no object to save.");
        var fit = new PresetFit(body.Name, placed.Objects.Where(o => body.WhoOf(o.Limb).Length == 0).Select((o, i) => o with { Id = i + 1, Called = null }).ToList());
        Directory.CreateDirectory(folder);
        var path = PathFor(name);
        return ProjectFiles.Alone(path, () =>
        {
            var preset = File.Exists(path) ? ReadOne(path).With(fit) : new ObjectPreset(name.Trim(), [fit]);
            ProjectFiles.Write(path, preset);
            return preset;
        });
    }

    public void Remove(string name, Rig body) => ProjectFiles.Alone(PathFor(name), () =>
    {
        var preset = ReadOne(PathFor(name));
        var left = preset.Fits.Where(f => f.Body != body.Name).ToList();
        if (left.Count == 0) throw new ProjectProblem("A preset needs at least one object.");
        ProjectFiles.Write(PathFor(name), preset with { Fits = left });
        return true;
    });

    public void Rename(string from, string to)
    {
        if (Project.FolderNameFor(to).Length == 0) throw new ProjectProblem("The preset needs a name with at least one letter or number.");
        var preset = Find(from) ?? throw new ProjectProblem($"There is no preset called \"{from}\".");
        var isSameFile = PathFor(from) == PathFor(to);
        if (!isSameFile && File.Exists(PathFor(to))) throw new ProjectProblem($"There is already a preset called \"{to.Trim()}\".");
        ProjectFiles.Alone(PathFor(to), () =>
        {
            ProjectFiles.Write(PathFor(to), preset with { Name = to.Trim() });
            return true;
        });
        if (!isSameFile) Delete(from);
    }

    public string FreeName(string name)
    {
        for (var number = 1; ; number++)
        {
            var candidate = number == 1 ? name : $"{name} {number}";
            if (!Has(candidate)) return candidate;
        }
    }

    public bool Has(string name) => Project.FolderNameFor(name).Length > 0 && File.Exists(PathFor(name));

    public void Delete(string name)
    {
        if (!Has(name)) return;
        var path = PathFor(name);
        ProjectFiles.Alone(path, () =>
        {
            File.Delete(path);
            return true;
        });
        File.Delete(path + ".lock");
    }

    private string PathFor(string name) => Path.Combine(folder, Project.FolderNameFor(name) + Ending);

    private static ObjectPreset ReadOne(string path)
    {
        var preset = ProjectFiles.Read<ObjectPreset>(path);
        if (preset.Fits.Count == 0 || preset.Fits.Any(f => f.Objects.Count == 0)) throw new ProjectProblem($"{path} holds no objects.");
        foreach (var item in preset.Fits.SelectMany(f => f.Objects)) _ = item.Offset;
        return preset;
    }
}
