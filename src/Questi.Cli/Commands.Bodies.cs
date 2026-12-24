using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands
{
    private const int BodyCell = 480;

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
        if (args.Words.Count == 0)
        {
            var say = new Answer();
            foreach (var known in library.Bodies) say.Line($"{known.Name}, {BodyPicture.InWords(known, null)}");
            return say;
        }
        var body = Arguments.Pick(library.Bodies, b => b.Name, string.Join(' ', args.Words), "body");
        if (!args.Has("height") && !args.Has("turn")) return ShowBody(args, library, body, body.Name);
        var (fresh, changed) = library.FitBody(body, ReadHeight(args), ReadTurn(args));
        return ShowBody(args, fresh, changed, $"{changed.Name} was changed");
    }

    private static double? ReadHeight(Arguments args) => args.Has("height") ? args.Number("height", 0) : null;

    private static int? ReadTurn(Arguments args) => args.Text("turn") is null ? null
        : args.Number("turn", 0) is var degrees && degrees == Math.Floor(degrees) && Math.Abs(degrees) <= 360 ? (int)degrees : throw new Mistake($"{args.Say("turn")} needs 0, 90, 180 or 270.");

    private static Answer ShowBody(Arguments args, Library known, Rig body, string title)
    {
        var beside = args.Text("beside") is { } wanted ? Arguments.Pick(known.Bodies, b => b.Name, wanted, "body") : known.Bodies.FirstOrDefault(b => b.Name != body.Name);
        var path = PicturePath(args.Text("out") ?? Path.Combine(known.Folder, "sheets", $"{Project.FolderNameFor(body.Name)}.png"));
        var say = new Answer { File = path, Picture = BodyPicture.Draw(body, beside, BodyCell) };
        say.Line($"{title}, {BodyPicture.InWords(body, beside)}, turned {body.Setup.Turn} degrees from the file.");
        say.Line($"The picture shows its front and its right side{(beside is null ? "" : $", next to {beside.Name}")}. If the left one does not show its face or front, change {args.Say("turn")}.");
        foreach (var line in new Anatomy(body).InWords()) say.Indented(line);
        var hidden = body.Joints.Select(j => j.Part).Where(p => !body.Parts.ContainsKey(p)).ToList();
        if (hidden.Count > 0) say.Indented($"Can be posed, but has no surface of its own: {string.Join(", ", hidden)}");
        if (body.Note.Length > 0) say.Line($"Note: {body.Note}");
        return say;
    }
}
