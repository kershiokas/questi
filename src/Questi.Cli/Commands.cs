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

    private (Take Take, string Body, Move? Move) ChooseTake(Arguments args)
    {
        if (args.Words.Count == 0 && FindProject(args) is { } project)
        {
            if (args.Has("while") || args.Has("body") || args.Has("holding"))
                throw new Mistake("A move in a project has its own body and object. Leave out --while, --body and --holding.");
            var chosen = NeedMove(project, args);
            var about = chosen.Description;
            var kind = about.From is null && chosen.LatestVersion == Move.FirstVersion && !args.Has("draft") ? ", empty pose so far" : "";
            return (PlayWanted(chosen, args), $"{about.Body}, {HoldingInWords(chosen)}{kind}", chosen);
        }
        if (args.Words.Count > 0 && (args.Has("project") || args.Has("move") || args.Has("version") || args.Has("draft")))
            throw new Mistake("Moves of a project are named with --move, without a name in front.");
        if (args.Words.Count == 0) throw new Mistake($"Which move? Add --project and --move, or choose from: {string.Join(", ", library.Moves.Select(m => m.Name))}.");
        var move = Arguments.Pick(library.Moves, m => m.Name, string.Join(' ', args.Words), "move");
        var scene = args.Text("while") is { } during ? Arguments.Pick(move.Scenes, s => s.Name, during, "scene") : move.Scenes[0];
        var body = args.Text("body") is { } name ? Arguments.Pick(library.Bodies, b => b.Name, name, "body") : library.Bodies[0];
        var ways = library.WaysToHold(body);
        var held = args.Text("holding") is { } thing ? Arguments.Pick(ways, w => w.Name, thing, "object") : ways[0];
        return (move.Play(scene, held.Body), $"{body.Name}, holding {held.Name.ToLowerInvariant()}", null);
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
        var known = library.FindProjects().Select(f => Path.GetFileName(f)).ToList();
        throw new Mistake("Which project? Add --project <name or folder>. " + (known.Count == 0
            ? "There are no projects yet. The user makes one in the window."
            : $"Known: {string.Join(", ", known)}."));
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

    private static Comment? ChooseComment(Arguments args, Move? move)
    {
        if (!args.Has("comment")) return null;
        if (move is null) throw new Mistake("--comment needs a project.");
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

    private static string? DefaultPath(Move? move, Comment? comment) => move is null ? null
        : Path.Combine(move.Folder, "sheets", comment is null ? "sheet.png" : $"comment_{comment.Id}.png");

    private static void WriteGoals(Answer say, Project project, Move? move)
    {
        if (project.Description.Goal.Length > 0) say.Line($"Goal of the project: {project.Description.Goal}");
        if (move is { Description.Goal.Length: > 0 }) say.Line($"Goal of the move: {move.Description.Goal}");
        if (move?.Description.LengthInWords is { } length) say.Line(length);
    }

    private static void WriteTable(Answer say, IReadOnlyList<double> times, List<(string Name, List<string> Cells)> columns)
    {
        var widths = columns.Select(c => Math.Max(c.Name.Length, c.Cells.Max(x => x.Length)) + 2).ToList();
        say.Line("time " + string.Concat(columns.Select((c, i) => c.Name.PadLeft(widths[i]))));
        for (var row = 0; row < times.Count; row++)
            say.Line($"{times[row]:0.000}" + string.Concat(columns.Select((c, i) => c.Cells[row].PadLeft(widths[i]))));
    }

    private string HoldingInWords(Move move) => move.ReadObjects(library) is { Objects.Count: > 0 } placed ? $"with {placed.InWords}" : library.Objects.Any(o => o.Name == move.Description.Holding) ? "holding nothing" : $"holding {move.Description.Holding.ToLowerInvariant()}";

    private static bool IsEmpty(Move move) => move.Description.From is null && move.LatestVersion == Move.FirstVersion;

    public static int CountOpen(Move move) => move.ReadNotes().Comments.Count(c => c.State == CommentState.Open);

    public static string CommentCount(int count) => Count(count, "open comment");

    private static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

    private static string Place(Vector3 p) => $"{Tenth(p.X):0.0} {Tenth(p.Y):0.0} {Tenth(p.Z):0.0}";

    private static double Tenth(double number) => Math.Round(number, 1) + 0.0;

    private static double Round(double number) => Math.Round(number, 3);
}
