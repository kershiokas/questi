using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands
{
    private const int BodyCell = 480;
    private const int SmallBodyCell = 160;
    private const int RangeCell = 220;
    private const int PoseCell = 200;

    public Answer ImportBody(Arguments args)
    {
        if (args.Words.Count != 1) throw new Mistake("Which file? Write: questi import-body body.glb");
        var file = Path.GetFullPath(args.Words[0]);
        var (fresh, body) = library.ImportBody(file, args.Text("name"), ReadHeight(args), ReadTurn(args) ?? 0);
        return ShowBody(args, fresh, body, $"{body.Name} was imported from {Path.GetFileName(file)}");
    }

    public Answer Body(Arguments args)
    {
        library.NeedBodies();
        if (args.Words.Count == 0) return ListBodies(args);
        var body = Arguments.Pick(library.Bodies, b => b.Name, string.Join(' ', args.Words), "body");
        if (!args.Has("height") && !args.Has("turn")) return ShowBody(args, library, body, body.Name);
        var (fresh, changed) = library.FitBody(body, ReadHeight(args), ReadTurn(args));
        return ShowBody(args, fresh, changed, $"{changed.Name} was changed");
    }

    public Answer Limits(Arguments args) => LimitJoints(args, args.Text("file") is { } file ? JointLimits.Parse(File.ReadAllText(file), Path.GetFileName(file)) : null);

    public Answer LimitJoints(Arguments args, IReadOnlyDictionary<string, WrittenLimit?>? changes)
    {
        library.NeedBodies();
        if (args.Words.Count == 0) throw new Mistake("Which body? Write: questi limits \"R15\"");
        var body = Arguments.Pick(library.Bodies, b => b.Name, string.Join(' ', args.Words), "body");
        if (changes is { Count: > 0 }) body = library.LimitJoints(body, changes).Body;
        var say = new Answer();
        if (body.Limits.IsEmpty)
        {
            say.Line($"{body.Name} has no joint limits. Joints: {string.Join(", ", body.Joints.Select(j => j.Part))}");
            return say;
        }
        var (picture, onlyBends) = BodyPicture.Ranges(body, changes is { Count: > 0 } ? changes.Keys.ToList() : body.Joints.Select(j => j.Part).ToList(), RangeCell);
        if (picture is not null)
            say = new Answer { File = PicturePath(args.Text("out") ?? Path.Combine(library.Folder, "sheets", $"{Project.FolderNameFor(body.Name)}_limits.png")), Picture = picture };
        var anatomy = new Anatomy(body);
        say.Line($"{body.Name}, normal range of its joints in degrees:");
        foreach (var (part, limit) in body.Limits.PerPair(body)) say.Indented($"{part}{(anatomy.TwinOf(part) is { } twin ? $" and {twin}" : "")}: {limit.InWords}");
        if (body.Joints.Select(j => j.Part).Where(p => body.Limits.For(p) is null).ToList() is { Count: > 0 } without) say.Indented($"Without a limit: {string.Join(", ", without)}");
        if (picture is not null) say.Line($"The picture shows a joint at each end of its {(onlyBends ? "bend" : "bend and side")}, the part has a red outline. If one bends a way it cannot, swap the signs.");
        if (changes is { Count: > 0 } && library.MovesWith(body.Name).Count > 0) say.Line("Saved versions keep playing with the limits they were made with. The check uses the new ones.");
        return say;
    }

    private string WithoutLimits(Rig body) => $"{body.Name} has no joint limits, so impossible bends are not reported.{(speech.SetsLimits is { } name ? $" Set them with {name}." : "")}";

    public Answer ListBodies(Arguments args)
    {
        library.NeedBodies();
        var project = FindProject(args);
        var say = new Answer
        {
            File = PicturePath(args.Text("out") ?? Path.Combine(library.Folder, "sheets", "bodies.png")),
            Picture = BodyPicture.Overview(library.Bodies, SmallBodyCell),
        };
        foreach (var body in library.Bodies)
        {
            var stands = new Anatomy(body).Chains.Count(c => c.OnFloor);
            say.Line($"{body.Name}, {BodyPicture.InWords(body, null)}, {Count(body.Joints.Count, "joint")}, {(stands == 0 ? "stands on no limb" : $"stands on {Count(stands, "limb")}")}"
                + (project?.Units is { } units ? $", {units.HeightOf(body)} high in {project.Description.Name}" : "")
                + (RobloxKind.Of(body) is { } kind ? $", has the joints of a Roblox {kind} character" : "")
                + (body.Name == project?.Description.Body ? $", main body of {project.Description.Name}" : ""));
        }
        say.Line(project is null ? "An animation only plays on a rig with the same joint names, so take the body the game uses."
            : project.Description.Body is not null ? "New moves take the main body."
            : $"{project.Description.Name} has no main body. An animation only plays on a rig with the same joint names, so take the body the game uses.");
        return say;
    }

    public Answer ListPoses(Arguments args)
    {
        var bodies = args.Has("move") ? NeedMove(NeedProject(args), args).BodyWith(library, PlacedObjects.None).Everyone.Select(m => m.Body).DistinctBy(b => b.Name).ToList()
            : [Arguments.Pick(library.Bodies, b => b.Name, args.Words.Count > 0 ? string.Join(' ', args.Words) : throw new Mistake("Which body? Write: questi poses \"Male\""), "body")];
        var with = bodies.FirstOrDefault(b => b.Poses.Count > 0);
        var say = with is null ? new Answer() : new Answer
        {
            File = PicturePath(args.Text("out") ?? Path.Combine(library.Folder, "sheets", $"{Project.FolderNameFor(with.Name)}_poses.png")),
            Picture = BodyPicture.Poses(with, with.Poses.Keys.ToList(), PoseCell),
        };
        foreach (var body in bodies) say.Line(PosesInWords(body) ?? $"{body.Name} has no poses. The user saves them in the window: POSES in an open move.");
        if (with is not null) say.Line($"The picture shows every pose of {with.Name} from two sides.");
        return say;
    }

    private static string? PosesInWords(Rig body)
    {
        if (body.Poses.Count == 0) return null;
        var anatomy = new Anatomy(body);
        return $"Ready poses of {body.Name}: " + string.Join(". ", body.Poses.GroupBy(p => string.Join(" and ", p.Value.Places(anatomy))).Select(g => $"For {g.Key}: {string.Join(", ", g.Select(p => p.Key))}")) + ".";
    }

    public Answer SetMainBody(Arguments args)
    {
        if (args.Words.Count == 0) throw new Mistake("Which body? Write: questi main-body R15, or none.");
        var wanted = string.Join(' ', args.Words);
        var project = NeedProject(args);
        var name = wanted.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : Arguments.Pick(library.Bodies, b => b.Name, wanted, "body").Name;
        project.WithBody(library, name);
        var say = new Answer();
        say.Line(name is null ? $"{project.Description.Name} has no main body any more." : $"New moves in {project.Description.Name} take {name}. Moves that exist keep their body.");
        return say;
    }

    private static double? ReadHeight(Arguments args) => args.Has("height") ? args.Number("height", 0) : null;

    private static int? ReadTurn(Arguments args) => args.Text("turn") is null ? null
        : args.Number("turn", 0) is var degrees && degrees == Math.Floor(degrees) && Math.Abs(degrees) <= 360 ? (int)degrees : throw new Mistake($"{args.Say("turn")} needs 0, 90, 180 or 270.");

    private Answer ShowBody(Arguments args, Library known, Rig body, string title)
    {
        var beside = args.Text("beside") is { } wanted ? Arguments.Pick(known.Bodies, b => b.Name, wanted, "body") : known.Bodies.FirstOrDefault(b => b.Name != body.Name);
        var path = PicturePath(args.Text("out") ?? Path.Combine(known.Folder, "sheets", $"{Project.FolderNameFor(body.Name)}.png"));
        var say = new Answer { File = path, Picture = BodyPicture.Draw(body, beside, BodyCell) };
        say.Line($"{title}, {BodyPicture.InWords(body, beside)}, turned {body.Setup.Turn} degrees from the file.");
        say.Line($"The picture shows its front and its right side{(beside is null ? "" : $", next to {beside.Name}")}. If the left one does not show its face or front, change {args.Say("turn")}.");
        var angles = new BodyAngles(body);
        foreach (var line in angles.Anatomy.InWords().Concat(angles.InWords())) say.Indented(line);
        var hidden = body.Joints.Select(j => j.Part).Where(p => !body.Parts.ContainsKey(p)).ToList();
        if (hidden.Count > 0) say.Indented($"Can be posed, but has no surface of its own: {string.Join(", ", hidden)}");
        say.Line(body.Limits.IsEmpty ? $"{WithoutLimits(body)}" : $"Joint limits: {string.Join(", ", body.Limits.PerPair(body).Select(l => l.Part))}. See them with {speech.SetsLimits}.");
        if (body.Note.Length > 0) say.Line($"Note: {body.Note}");
        return say;
    }
}
