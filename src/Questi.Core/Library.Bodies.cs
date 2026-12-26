using System.Collections.Concurrent;

namespace Questi.Core;

public sealed partial record Library
{
    private const string BodiesFolder = "rigs";

    public static readonly IReadOnlyList<string> BodyEndings = [".glb", ".rbxm", ".rbxmx"];

    private static readonly ConcurrentDictionary<string, (DateTime Changed, long Length, Rig Body)> KnownBodies = new(StringComparer.OrdinalIgnoreCase);

    public static Rig ReadBody(string file)
    {
        var ending = Path.GetExtension(file).ToLowerInvariant();
        if (!BodyEndings.Contains(ending)) throw new ProjectProblem($"{(ending.Length == 0 ? "This file" : ending)} cannot be read as a body. Use {string.Join(", ", BodyEndings)}. In Blender: File, Export, glTF 2.0, format glTF Binary.");
        if (!File.Exists(file)) throw new ProjectProblem($"There is no file {file}.");
        try
        {
            var body = LoadRig(file);
            return body.Parts.Count > 0 ? body : throw new InvalidDataException("It has no parts.");
        }
        catch (Exception problem) when (problem is not (IOException or UnauthorizedAccessException) || problem is InvalidDataException)
        {
            throw new ProjectProblem($"{Path.GetFileName(file)} cannot be used. {problem.Message}");
        }
    }

    public Rig NeedBodies() => Bodies.Count > 0 ? Bodies[0] : throw new ProjectProblem("There are no bodies yet. Import one first.");

    public string FreeBodyName(string wanted)
    {
        var plain = new string(wanted.Replace('_', ' ').Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim(' ', '.');
        plain = plain.Length == 0 ? "Body" : char.ToUpperInvariant(plain[0]) + plain[1..];
        for (var number = 1; ; number++)
            if ((number == 1 ? plain : $"{plain} {number}") is var name && !IsBodyNameTaken(name)) return name;
    }

    private bool IsBodyNameTaken(string name) =>
        Bodies.Concat(Skeletons).Any(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        || Directory.Exists(Path.Combine(Folder, BodiesFolder))
            && Directory.EnumerateFiles(Path.Combine(Folder, BodiesFolder)).Any(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase));

    public (Library Library, Rig Body) ImportBody(string file, string? name = null, double? height = null, int turn = 0)
    {
        var read = ReadBody(file);
        turn = BodyFit.Whole(turn);
        var scale = height is { } wanted ? BodyFit.ScaleFor(read, wanted) : 1;
        if (name is not null && name.Trim() is var given)
        {
            if (given.Length == 0 || given.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || given.EndsWith('.')) throw new ProjectProblem($"\"{given}\" cannot be a name.");
            if (IsBodyNameTaken(given)) throw new ProjectProblem($"There is already a body called \"{given}\".");
            name = given;
        }
        name ??= FreeBodyName(Path.GetFileNameWithoutExtension(file));
        var folder = Path.Combine(Folder, BodiesFolder);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name + Path.GetExtension(file).ToLowerInvariant());
        File.Copy(file, copy);
        if (turn != 0 || scale != 1) Setup.None.Fitted(turn, scale).Write(copy);
        var library = WithFreshBodies();
        return (library, library.BodyCalled(name));
    }

    public (Library Library, Rig Body) FitBody(Rig body, double? height, int? turn)
    {
        var file = body.Source ?? throw new ProjectProblem($"{body.Name} has no file.");
        var setup = Setup.Read(file);
        var (degrees, scale) = (turn is { } wanted ? BodyFit.Whole(wanted) : setup.Turn, setup.Scale ?? 1);
        if (height is { } high && Math.Abs(high - BodyFit.HeightOf(body)) > 1e-4) scale = BodyFit.ScaleFor(body.AsInFile ?? body, high);
        if (degrees == setup.Turn && scale == (setup.Scale ?? 1)) return (this, body);
        if (MovesWith(body.Name) is { Count: > 0 } users)
            throw new ProjectProblem($"{body.Name} is used by {string.Join(", ", users.Take(3))}{(users.Count > 3 ? $" and {users.Count - 3} more" : "")}. Import the file again under another name to change it.");
        var library = Store(file, setup.Fitted(degrees, scale));
        return (library, library.BodyCalled(body.Name));
    }

    public (Library Library, Rig Body) LimitJoints(Rig body, IReadOnlyDictionary<string, WrittenLimit?> changes)
    {
        var file = body.Source ?? throw new ProjectProblem($"{body.Name} has no file.");
        var (anatomy, known) = (new Anatomy(body), body.Joints.Select(j => j.Part).ToHashSet());
        var setup = Setup.Read(file);
        var limits = (setup.Limits ?? body.ReadyLimits.Write(body)).ToDictionary();
        var done = new Dictionary<string, WrittenLimit?>();
        foreach (var (part, limit) in changes)
        {
            if (!known.Contains(part)) throw new ProjectProblem($"{body.Name} has no joint \"{part}\". It has: {string.Join(", ", known)}.");
            var read = limit?.Read(part);
            var twin = anatomy.TwinOf(part);
            if (twin is not null && done.TryGetValue(twin, out var other) && other?.Read(twin) != read) throw new ProjectProblem($"{part} and {twin} are a pair and share one limit. Name only one of them.");
            done[part] = limit;
            limits.Remove(part);
            if (twin is not null) limits.Remove(twin);
            if (limit is not null) limits[part] = limit;
        }
        var library = Store(file, setup with { Limits = limits });
        return (library, library.BodyCalled(body.Name));
    }

    public IReadOnlyList<string> MovesWith(string body)
    {
        var users = new List<string>();
        foreach (var folder in FindProjects())
        {
            var project = Project.Open(folder);
            users.AddRange(project.ReadMoves()
                .Where(m => m.Description.Body == body || m.ReadCharacters().Others.Any(c => c.Body == body))
                .Where(m => !m.IsEmpty || m.HasDraft || m.ReadObjects().Objects.Count > 0)
                .Select(m => $"{m.Description.Name} in {project.Description.Name}"));
        }
        users.AddRange(Presets.Read().Where(p => p.Fits.Any(f => f.Body == body)).Select(p => $"the preset {p.Name}"));
        return users;
    }

    public Library WithFreshBodies()
    {
        return this with { Bodies = ReadBodies(Folder, ReadyLimits, ReadyPoses, []) };
    }

    private static List<Rig> ReadBodies(string folder, IReadOnlyList<ReadyLimits> ready, IReadOnlyList<ReadyPoses> poses, List<string> problems) =>
        ReadAll(Path.Combine(folder, BodiesFolder), [".json", .. BodyEndings], path => WithSetup(LoadBody(path), ready, poses, problems), problems);

    private static Rig LoadRig(string path)
    {
        var about = new FileInfo(path);
        if (KnownBodies.TryGetValue(path, out var known) && known.Changed == about.LastWriteTimeUtc && known.Length == about.Length) return known.Body;
        var body = Rig.Load(path);
        KnownBodies[path] = (about.LastWriteTimeUtc, about.Length, body);
        return body;
    }
}
