using System.Numerics;
using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands(Library library, Speech speech)
{
    private static (double From, double To) ReadStretch(Arguments args, double from, double to, double length, bool mayBeOneMoment)
    {
        (from, to) = (args.Number("from", from), args.Number("to", to));
        if (from < 0 || to > length || from > to || (from == to && !mayBeOneMoment))
            throw new Mistake($"{args.Say("from")} and {args.Say("to")} must stay between 0 and {length:0.000} s, with {args.Say("from")} first.");
        return (from, to);
    }

    private static IReadOnlyList<double> ReadMoments(Arguments args, IReadOnlyList<string> exact, FrameSource source, int most)
    {
        var times = exact.Select(t => Arguments.ToNumber(t, "at")).ToList();
        if (times.Count == 0 || times.Count > most) throw new Mistake($"{args.Say("at")} needs 1 to {most} times.");
        if (times.Any(t => t < 0 || t > source.Length)) throw new Mistake($"{args.Say("at")} must stay between 0 and {source.Length:0.000} s.");
        return times.Select(source.Snap).Distinct().Order().ToList();
    }

    private static string PicturePath(string wanted)
    {
        var path = Path.GetFullPath(wanted);
        return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? path : throw new Mistake("--out must end with .png.");
    }

    private (Take Take, string Body, Move Move) ChooseTake(Arguments args)
    {
        if (args.Words.Count > 0) throw new Mistake("Moves are named with --project and --move, without a name in front.");
        var move = NeedMove(NeedProject(args), args);
        return (PlayWanted(move, args), $"{move.Description.Body}{string.Concat(move.ReadCharacters().Others.Select(c => $" and {c.Name} ({c.Body})"))}, {ObjectsInWords(move)}{(move.IsEmpty && !args.Has("draft") ? ", empty pose so far" : "")}", move);
    }

    private static IReadOnlyList<double> ChooseTimes(Arguments args, Take take, int usual, Comment? comment)
    {
        if (comment is { Target.IsFrame: true } && !args.Has("at") && !args.Has("from") && !args.Has("to")) return [comment.Target.From!.Value];
        if (args.List("at") is { } exact)
        {
            var times = exact.Select(t => Arguments.ToNumber(t, "at")).Distinct().Order().ToList();
            if (times.Count is 0 or > 24) throw new Mistake($"{args.Say("at")} needs 1 to 24 times.");
            if (times[0] < 0 || times[^1] > take.Length) throw new Mistake($"{args.Say("at")} must stay between 0 and {take.Length:0.000} s.");
            return times;
        }
        var (from, to) = ReadStretch(args, comment?.Target.From ?? 0, comment?.Target.To ?? take.Length, take.Length, false);
        var count = args.Whole("frames", usual, 1, 24);
        return args.Has("even") ? Moments.Even(from, to, count) : Moments.WhereItMoves(take, from, to, count);
    }

    private Project? FindProject(Arguments args)
    {
        if (args.Text("project") is not { } wanted)
        {
            for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
                if (Project.IsProject(folder.FullName)) return Project.Open(folder.FullName);
            return null;
        }
        if (Project.IsProject(wanted)) return Project.Open(wanted);
        var known = library.FindProjects();
        if (known.Count == 0) throw new Mistake($"No project was found in {Path.GetFullPath(wanted)}, and {library.ProjectsFolder} has none.");
        return Project.Open(Arguments.Pick(known, f => Path.GetFileName(f), wanted, "project"));
    }

    public Project NeedProject(Arguments args)
    {
        if (FindProject(args) is { } project) return project;
        if (args.Text("move") is { } move && ProjectWith(move, library.FindProjects().Select(Project.Open).ToList()) is { } only) return only;
        var known = library.FindProjects().Select(f => Path.GetFileName(f)).ToList();
        throw new Mistake("Which project? Add --project <name or folder>. " + (known.Count == 0
            ? "There are no projects yet. Make one with: questi new-project \"Name\""
            : $"Known: {string.Join(", ", known)}."));
    }

    public static Project? ProjectWith(string move, IReadOnlyList<Project> projects)
    {
        var wanted = Arguments.Plain(move);
        var having = projects.Where(p => p.ReadMoves().Any(m => Arguments.Plain(m.Description.Name) == wanted || Arguments.Plain(Path.GetFileName(m.Folder)) == wanted)).ToList();
        if (having.Count > 1) throw new Mistake($"There is a move \"{move}\" in several projects. Give one of: {string.Join(", ", having.Select(p => Path.GetFileName(p.Folder)))}.");
        return having.FirstOrDefault();
    }

    private static Move NeedMove(Project project, Arguments args)
    {
        var moves = project.FindMoves();
        if (moves.Count == 0) throw new Mistake($"The project {project.Description.Name} has no moves yet.");
        if (args.Text("move") is { } wanted) return Move.Open(project, Arguments.Pick(moves, f => Path.GetFileName(f), wanted, "move"));
        for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
            if (moves.Contains(folder.FullName, StringComparer.OrdinalIgnoreCase)) return Move.Open(project, folder.FullName);
        return moves.Count == 1 ? Move.Open(project, moves[0])
            : throw new Mistake($"Which move? Add {args.Say("move")}. The project has: {string.Join(", ", moves.Select(m => Path.GetFileName(m)))}.");
    }

    private static Comment? ChooseComment(Arguments args, Move move)
    {
        if (!args.Has("comment")) return null;
        return move.ReadNotes().Find(args.Whole("comment", 0, 1, int.MaxValue));
    }

    private Take PlayWanted(Move move, Arguments args)
    {
        if (!args.Has("draft")) return move.Play(library, args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : null);
        if (args.Has("version")) throw new Mistake($"Choose {args.Say("draft")} or {args.Say("version")}, not both.");
        NeedDraft(move);
        return move.PlayDraft(library);
    }

    private void NeedDraft(Move move)
    {
        if (!move.HasDraft) throw new Mistake($"{move.Description.Name} has no draft. {speech.MakesADraft}");
    }

    private static string Which(Arguments args, Move move) =>
        args.Has("draft") ? "draft" : $"version {(args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : move.LatestVersion)}";

    private static string DefaultPath(Move move, Comment? comment) =>
        Path.Combine(move.Folder, "sheets", comment is null ? "sheet.png" : $"comment_{comment.Id}.png");

    private void WriteBody(Answer say, Move move)
    {
        say.Line("The body, read from its joints:");
        var angles = new BodyAngles(move.BodyWith(library, PlacedObjects.None));
        foreach (var line in angles.Anatomy.InWords().Concat(angles.InWords())) say.Indented(line);
        foreach (var member in move.BodyWith(library, PlacedObjects.None).Everyone.DistinctBy(m => m.Body.Name))
            if (member.Body.Limits.PerPair(member.Body).Where(l => l.Limit.Bend is { FoldsOneWay: true, IsFree: false } bend && bend.High > bend.Low).ToList() is { Count: > 0 } hinges)
                say.Indented($"Fold one way only, normal bend: {string.Join(", ", hinges.Select(h => $"{member.Prefix}{h.Part} {h.Limit.Bend}"))}. The other side is the same");
        var points = move.BodyWith(library, move.ReadObjects()).ObjectPoints;
        if (points.Count > 0) say.Indented($"Points on objects: {string.Join(", ", points.Select(p => $"{p.Name}, held by {p.Part}"))}");
        foreach (var item in move.BodyWith(library, move.ReadObjects()).Objects)
            say.Indented($"Object: {item.Name}{(item.Model == item.Name || item.Name.StartsWith($"{item.Model} ") ? "" : $", now a {item.Model}")}, held by {item.Limb}, {(item.Tip is { } tip ? $"its tip is {tip.Length():0.0} from the grip" : $"{item.Size.X:0.0} x {item.Size.Y:0.0} x {item.Size.Z:0.0} large")}{(item.Grips.Count == 0 ? "" : item.Grips.Count == 1 ? ", 1 grip marked on it" : $", {item.Grips.Count} grips marked on it")}");
        var gravity = move.Project.Gravity;
        foreach (var body in move.BodyWith(library, PlacedObjects.None).Everyone.Select(m => m.Body).DistinctBy(b => b.Name))
            if (PosesInWords(body) is { } poses) say.Indented(poses);
        if (move.Project.Units is { } units)
            say.Line($"Engine: {units.Engine ?? "custom"}, {units.UnitInWords(library.Engines)}. {string.Join(", ", move.BodyWith(library, PlacedObjects.None).Everyone.DistinctBy(m => m.Body.Name).Select(m => $"{m.Body.Name} is {units.HeightOf(m.Body)} high"))}");
        say.Line($"Gravity: {move.Project.Units?.GravityInWords ?? gravity.ToString("0.###")}. A flight of 0.3 s is {FlightArc.HeightOf(gravity, 0.3):0.0#} high, 0.5 s is {FlightArc.HeightOf(gravity, 0.5):0.0#}, 0.8 s is {FlightArc.HeightOf(gravity, 0.8):0.0#}");
    }

    private static void WriteGoals(Answer say, Project project, Move? move)
    {
        if (project.Description.Goal.Length > 0) say.Line($"Goal of the project: {project.Description.Goal}");
        if (move is { Description.Goal.Length: > 0 }) say.Line($"Goal of the move: {move.Description.Goal}");
        foreach (var wish in move?.WishesInWords() ?? []) say.Line(wish);
    }

    private static void WriteTable(Answer say, IReadOnlyList<double> times, List<(string Name, List<string> Cells)> columns)
    {
        var widths = columns.Select(c => Math.Max(c.Name.Length, c.Cells.Max(x => x.Length)) + 2).ToList();
        say.Line("time " + string.Concat(columns.Select((c, i) => c.Name.PadLeft(widths[i]))));
        for (var row = 0; row < times.Count; row++)
            say.Line($"{times[row]:0.000}" + string.Concat(columns.Select((c, i) => c.Cells[row].PadLeft(widths[i]))));
    }

    private static string ObjectsInWords(Move move) => move.ReadObjects() is { Objects.Count: > 0 } placed ? $"with {placed.InWords}" : "no objects";

    public static int CountOpen(Move move) => move.ReadNotes().Comments.Count(c => c.State == CommentState.Open);

    public static string CommentCount(int count) => Count(count, "open comment");

    private static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

    private static string Place(Vector3 p) => $"{Tenth(p.X):0.0} {Tenth(p.Y):0.0} {Tenth(p.Z):0.0}";

    private static double Tenth(double number) => Math.Round(number, 1) + 0.0;

    private static double Round(double number) => Math.Round(number, 3);
}
