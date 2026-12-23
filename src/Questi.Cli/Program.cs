using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Questi.Core;

namespace Questi.Cli;

public static class Program
{
    private const string Help = """
        questi info                 what can be looked at
        questi info <move>          length, stretches, and where hands, feet and blade are over time
        questi animate              how to change an animation, read this first when you are asked to
        questi draft                writes the current animation of a move to a file you can change
        questi save                 makes the draft the new version: --by "name and model" --changes "what changed"
        questi versions             all versions of a move and what changed
        questi check <move>         snaps, impossible bends, sliding feet, parts going through each other
        questi sheet <move>         one picture with several frames from several angles
        questi projects             projects in the projects folder. A project holds many moves
        questi moves                the moves of a project
        questi new "Kick"           adds a move that starts from an empty pose
        questi comments             open comments of all moves, and what is good and must not change
        questi reply 3 "text"       says what was changed for comment 3 of a move
        questi refs                 the project's references, each with one picture of its frames
        questi wall --ref 2         a new picture of frames, for a closer look at a reference
        questi wall <video>         the same for any video, GIF or pictures, without a project
        questi compare --ref 2      the reference's frames above ours

        For wall:
          --from <s> --to <s> --frames <count> --even --at <times> --out <file.png>
          --crop x,y,width,height   only this part of the picture, each from 0 to 1

        For compare:
          --at <times>              which reference frames, otherwise those the user picked
          --from <s> --to <s>       which stretch of ours, otherwise the whole move
          --view <name>             from where ours is seen, right if not given

        Projects:
          --project <name|folder>   not needed inside the project's folder
          --move <name>             which move of the project. Not needed when it has only one. For comments: only this move
          --version <number>        for info, check, sheet, compare and draft: an older version, otherwise the newest
          --draft                   for info, check, sheet and compare: the draft that is not saved yet
          --fresh                   for draft: start over although a draft exists
          --length <s>              for draft: the whole move slower or faster, all times are changed
          --comment <number>        for info and sheet: only the moment and body part of that comment
          --all                     for comments: also the answered and closed ones
          --file <text.txt>         for reply: reads a longer answer from a file

        For new:
          --goal <text> --length <s> --body <name> --holding <name>    otherwise like the project's last move

        For every command with a move:
          --while <name>            what the body does at the same time, such as standing
          --body <name>             which body
          --holding <name>          which object, or nothing
          --json                    numbers for programs

        For info and sheet:
          --at 0.1,0.15             exact times in seconds
          --frames <count>          how many frames, spread to where most happens
          --even                    spread the frames evenly instead
          --from <s> --to <s>       only this stretch

        For sheet:
          --views front,right,top   from front, back, left, right, top, corner
          --close                   zoom in on the body, the blade may leave the picture
          --cell <pixels>           size of one frame, 256 if it fits
          --out <file.png>          where to save, otherwise in the sheets folder
        """;

    private static readonly string[] MoveOptions = ["while", "body", "holding", "project", "move", "version"];
    private static readonly string[] WallOptions = ["from", "to", "frames", "at", "crop", "out"];
    private static readonly string[] TimeOptions = ["at", "frames", "from", "to", "comment"];

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
            {
                Console.WriteLine(Help);
                return 0;
            }
            var rest = args.Skip(1);
            switch (args[0])
            {
                case "info": Info(new Arguments(rest, [.. MoveOptions, .. TimeOptions], ["json", "even", "draft"])); return 0;
                case "check": Check(new Arguments(rest, MoveOptions, ["json", "draft"])); return 0;
                case "sheet": DrawSheet(new Arguments(rest, [.. MoveOptions, .. TimeOptions, "views", "cell", "out"], ["json", "even", "close", "draft"])); return 0;
                case "projects": ListProjects(new Arguments(rest, [], ["json"])); return 0;
                case "animate": Console.WriteLine(Guide.Text); return 0;
                case "draft": StartDraft(new Arguments(rest, ["project", "move", "version", "length"], ["fresh"])); return 0;
                case "save": Save(new Arguments(rest, ["project", "move", "by", "changes"], [])); return 0;
                case "versions": ListVersions(new Arguments(rest, ["project", "move"], ["json"])); return 0;
                case "moves": ListMoves(new Arguments(rest, ["project"], ["json"])); return 0;
                case "new": AddMove(new Arguments(rest, ["project", "goal", "length", "body", "holding"], [])); return 0;
                case "comments": ShowComments(new Arguments(rest, ["project", "move"], ["json", "all"])); return 0;
                case "reply": Answer(new Arguments(rest, ["project", "move", "file"], [])); return 0;
                case "refs": ListReferences(new Arguments(rest, ["project"], ["json"])); return 0;
                case "wall": DrawWall(new Arguments(rest, ["project", "ref", .. WallOptions], ["json", "even"])); return 0;
                case "compare": Compare(new Arguments(rest, ["project", "move", "version", "ref", "at", "from", "to", "view", "out"], ["json", "draft"])); return 0;
                default: throw new Mistake($"Unknown command \"{args[0]}\".\n\n{Help}");
            }
        }
        catch (Exception problem) when (problem is Mistake or ProjectProblem or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(problem.Message);
            return 2;
        }
    }

    private static void Info(Arguments args)
    {
        var library = Library.Load();
        if (args.Words.Count == 0 && FindProject(library, args) is null)
        {
            ListEverything(library, args.Has("json"));
            return;
        }
        var (take, body, move) = ChooseTake(library, args);
        var comment = ChooseComment(args, move);
        var times = ChooseTimes(args, take, 8, comment);
        var summary = Summary.Of(take, times);
        if (args.Has("json"))
        {
            WriteJson(new
            {
                title = take.Title,
                body,
                project = move?.Project.Folder,
                projectGoal = move?.Project.Description.Goal,
                goal = move?.Description.Goal,
                note = take.Body.Note,
                length = Round(take.Length),
                stretches = take.Stretches.Select(s => new { s.Name, s.From, s.To }),
                summary.EndsWhereItStarts,
                times = times.Select(Round),
                places = summary.Tracks.ToDictionary(t => t.Name, t => t.Places.Select(p => new[] { Round(p.X), Round(p.Y), Round(p.Z) })),
                turnedLeft = summary.Facings.ToDictionary(f => f.Part, f => f.LeftTurn.Select(Round)),
                leanedBack = summary.Facings.ToDictionary(f => f.Part, f => f.BackwardLean.Select(Round)),
                fastest = summary.Tracks.ToDictionary(t => t.Name, t => new { speed = Round(t.TopSpeed), at = Round(t.TopSpeedAt) }),
            });
            return;
        }
        Console.WriteLine(take.Title);
        if (move is not null)
        {
            Console.WriteLine($"Move: {move.Description.Name}, {Which(args, move)}, in {move.Folder}");
            WriteGoals(move.Project, move);
            Console.WriteLine($"Open comments: {move.ReadNotes().Comments.Count(c => c.State == CommentState.Open)}");
        }
        Console.WriteLine($"Body: {body}");
        if (take.Body.Note.Length > 0) Console.WriteLine($"Note: {take.Body.Note}");
        Console.WriteLine($"Length: {take.Length:0.000} s at {Take.FrameRate:0} frames per second");
        foreach (var stretch in take.Stretches) Console.WriteLine($"Stretch: {stretch.Name} from {stretch.From:0.000} to {stretch.To:0.000} s");
        Console.WriteLine($"Ends in the pose it starts with: {(summary.EndsWhereItStarts ? "yes" : "no")}");
        Console.WriteLine(take.Floor is null ? "Floor: none, the body is in the air" : $"Floor: {-take.Floor.Value:0.0} below the middle of the body");
        Console.WriteLine();
        Console.WriteLine("Places, measured from the middle of the body: right, up, forward");
        WriteTable(times, summary.Tracks.Select(t => (t.Name, t.Places.Select(Place).ToList())).ToList());
        Console.WriteLine();
        Console.WriteLine("Turned to its own left (minus is right) / leaned back (minus is forward), in degrees");
        WriteTable(times, summary.Facings.Select(f => (f.Part, f.LeftTurn.Zip(f.BackwardLean, (l, b) => $"{Math.Round(l) + 0.0:0} / {Math.Round(b) + 0.0:0}").ToList())).ToList());
        Console.WriteLine();
        Console.WriteLine("Fastest: " + string.Join(", ", summary.Tracks.OrderByDescending(t => t.TopSpeed)
            .Select(t => $"{t.Name} {t.TopSpeed:0}/s at {t.TopSpeedAt:0.000}")));
    }

    private static void ListEverything(Library library, bool json)
    {
        var moves = library.Moves.Select(m => new { m.Name, Length = Round(m.Length), While = m.Scenes.Select(s => s.Name).ToArray() }).ToList();
        if (json)
        {
            WriteJson(new { moves, bodies = library.Bodies.Select(b => b.Name), objects = library.Objects.Select(o => o.Name), library.Problems });
            return;
        }
        Console.WriteLine("Moves:");
        foreach (var move in moves) Console.WriteLine($"  {move.Name}, {move.Length:0.000} s, while {string.Join(", ", move.While)}");
        Console.WriteLine("Bodies: " + string.Join(", ", library.Bodies.Select(b => b.Name)));
        Console.WriteLine("Objects: " + string.Join(", ", library.Objects.Select(o => o.Name)));
        Console.WriteLine("The first of each is used when nothing is chosen.");
        foreach (var problem in library.Problems) Console.WriteLine($"Problem: {problem}");
    }

    private static void Check(Arguments args)
    {
        var library = Library.Load();
        var (take, body, move) = ChooseTake(library, args);
        var findings = new MotionCheck(take, library.Limits, move?.GoodParts(library)).Run();
        if (args.Has("json"))
        {
            WriteJson(new
            {
                title = take.Title,
                body,
                findings = findings.Select(f => new
                {
                    level = f.Level.ToString().ToLowerInvariant(), f.Kind, f.Part,
                    from = Round(f.From), to = Round(f.To), worstAt = Round(f.WorstAt), amount = Round(f.Amount), f.Text,
                }),
            });
            return;
        }
        Console.WriteLine($"{take.Title}, {body}");
        WriteFindings(findings);
    }

    private static void WriteFindings(IReadOnlyList<Finding> findings)
    {
        var problems = findings.Count(f => f.Level == Level.Problem);
        Console.WriteLine($"{problems} {(problems == 1 ? "problem" : "problems")}, {findings.Count - problems} to look at");
        foreach (var f in findings)
            Console.WriteLine($"{(f.Level == Level.Problem ? "PROBLEM" : "LOOK   ")} {f.From:0.000} to {f.To:0.000} s, worst at {f.WorstAt:0.000}: {f.Text}");
    }

    private static void DrawSheet(Arguments args)
    {
        var library = Library.Load();
        var (take, body, move) = ChooseTake(library, args);
        var comment = ChooseComment(args, move);
        var plain = !new[] { "at", "frames", "from", "to", "views", "cell", "close", "even" }.Any(args.Has);
        if (plain && comment?.Likeness is { } likeness)
        {
            SaveComparison(args, move!, take, comment.Target, likeness, args.Text("out") ?? DefaultPath(move, comment)!);
            return;
        }
        if (plain && comment?.Drawing is { } drawing)
        {
            RedrawDrawing(args, move!, comment, drawing, take, body);
            return;
        }
        var times = ChooseTimes(args, take, 6, comment);
        var views = (args.List("views") ?? ["front", "right", "top"]).Select(v => Arguments.Pick(View.All, a => a.Name, v, "view")).ToList();
        if (views.Count == 0) throw new Mistake("--views needs at least one name, such as front.");
        var cell = args.Whole("cell", Math.Min(256, 1560 / times.Count), 64, 1024);
        var path = PreparePath(args.Text("out") ?? DefaultPath(move, comment) ?? Path.Combine("sheets", string.Join('_', take.Title.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant() + ".png"));
        var sheet = Sheet.Draw(take, times, views, cell, args.Has("close"), comment?.Target.Part);
        sheet.SavePng(path);
        if (args.Has("json"))
        {
            WriteJson(new { path, sheet.Width, sheet.Height, times = times.Select(Round), views = views.Select(v => v.Name), note = take.Body.Note });
            return;
        }
        Console.WriteLine(path);
        Console.WriteLine($"{take.Title}, {body}, {sheet.Width} x {sheet.Height} pixels");
        Console.WriteLine($"Columns: {string.Join(", ", times.Select(t => $"{t:0.000}"))} s. Rows: {string.Join(", ", views.Select(v => v.Name))}.");
        if (take.Body.Blades.Any()) Console.WriteLine("The yellow line is the way the blade tip has come since the first column.");
        if (comment?.Target.Part is { } marked) Console.WriteLine($"{marked} has a red outline and is lighter, because comment {comment.Id} is about it.");
        if (take.Stretches.Count > 0) Console.WriteLine("A red label means the frame is inside the stretch named on it.");
        if (take.Body.Note.Length > 0) Console.WriteLine(take.Body.Note);
    }

    private static void RedrawDrawing(Arguments args, Move move, Comment comment, Drawing drawing, Take take, string body)
    {
        var path = PreparePath(args.Text("out") ?? DefaultPath(move, comment)!);
        var (picture, angles) = DrawingSheet.Draw(take, drawing);
        picture.SavePng(path);
        if (args.Has("json"))
        {
            WriteJson(new { path, picture.Width, picture.Height, time = Round(drawing.Time), angles, drawn = drawing.Words, note = take.Body.Note });
            return;
        }
        Console.WriteLine(path);
        Console.WriteLine($"{take.Title}, {body}, {picture.Width} x {picture.Height} pixels, at {drawing.Time:0.000} s");
        Console.WriteLine($"Angles: {string.Join(", ", angles)}.");
        Console.WriteLine("Pink is what the user drew. In the other angles a pink dot marks where the drawing starts on the body.");
        if (drawing.Goal is not null) Console.WriteLine("The pink arrow in the other angles is worked out from the two drawn arrows.");
        foreach (var line in drawing.Words) Console.WriteLine($"Drawn: {line}");
        if (take.Body.Note.Length > 0) Console.WriteLine(take.Body.Note);
    }

    private static void ListReferences(Arguments args)
    {
        var project = NeedProject(Library.Load(), args);
        var book = project.ReadReferences();
        if (args.Has("json"))
        {
            WriteJson(book.References.Select(r => new
            {
                r.Id, r.Name, r.Note, kind = r.Kind.ToString().ToLowerInvariant(), length = Round(r.Length), r.From, r.To, r.Frames, wall = project.WallOf(r.Id),
            }));
            return;
        }
        if (book.References.Count == 0) Console.WriteLine("The project has no references.");
        foreach (var reference in book.References)
        {
            Console.WriteLine($"Reference {reference.Id}, {reference.Name}" + (reference.HasTime ? $", {reference.Length:0.0} s long" : $", {reference.Files.Count} {(reference.Files.Count == 1 ? "picture" : "pictures")}"));
            if (reference.Note.Length > 0) WriteIndented(reference.Note);
            WriteIndented($"Frames: {string.Join(", ", reference.Frames.Select(reference.FrameInWords))}");
            WriteIndented($"In one picture: {project.WallOf(reference.Id)}");
        }
    }

    private static void DrawWall(Arguments args)
    {
        Reference? reference = null;
        FrameSource source;
        string path;
        if (args.Has("ref"))
        {
            if (args.Words.Count > 0) throw new Mistake("Give a file or --ref, not both.");
            var project = NeedProject(Library.Load(), args);
            reference = project.ReadReferences().Find(args.Whole("ref", 0, 1, int.MaxValue));
            source = project.OpenSource(reference);
            path = Path.Combine(project.Folder, "sheets", $"reference_{reference.Id}.png");
        }
        else
        {
            if (args.Words.Count == 0) throw new Mistake("Which file? Write: questi wall clip.mp4, or questi wall --ref 2 in a project.");
            foreach (var word in args.Words.Where(w => !File.Exists(w))) throw new Mistake($"There is no file {Path.GetFullPath(word)}.");
            source = FrameSource.Open(args.Words.Select(Path.GetFullPath).ToList());
            path = Path.Combine("sheets", Path.GetFileNameWithoutExtension(args.Words[0]) + "_wall.png");
        }
        path = PreparePath(args.Text("out") ?? path);
        var crop = args.List("crop") is not { } sides ? reference?.Crop ?? Crop.Whole
            : sides.Count == 4 ? new Crop(Arguments.ToNumber(sides[0], "crop"), Arguments.ToNumber(sides[1], "crop"), Arguments.ToNumber(sides[2], "crop"), Arguments.ToNumber(sides[3], "crop"))
            : throw new Mistake("--crop needs four numbers: x,y,width,height.");
        if (!crop.IsUsable) throw new Mistake("--crop must stay inside the picture, with numbers from 0 to 1.");
        var last = source.LastMoment;
        IReadOnlyList<double> times;
        if (args.List("at") is { } exact) times = ReadMoments(exact, source, 24);
        else
        {
            var from = args.Number("from", reference?.From ?? 0);
            var to = args.Number("to", reference?.To ?? last);
            if (from < 0 || to > source.Length || from > to) throw new Mistake($"--from and --to must stay between 0 and {source.Length:0.000} s, with --from first.");
            times = source.PickFrames(from, to, crop, args.Whole("frames", 12, 1, 24), args.Has("even"));
        }
        var hasTime = reference?.HasTime ?? FrameSource.KindOf(args.Words) != ReferenceKind.Pictures;
        var labels = times.Select((t, i) => hasTime ? $"{t:0.000} s" : $"picture {t + 1:0}").ToList();
        var wall = Wall.Draw(source.Read(times), labels, crop);
        wall.SavePng(path);
        if (args.Has("json"))
        {
            WriteJson(new { path, wall.Width, wall.Height, times = times.Select(Round) });
            return;
        }
        Console.WriteLine(path);
        Console.WriteLine($"{wall.Width} x {wall.Height} pixels, frames in reading order: {string.Join(", ", labels)}");
    }

    private static void Compare(Arguments args)
    {
        var library = Library.Load();
        var project = NeedProject(library, args);
        var move = NeedMove(project, args);
        if (!args.Has("ref")) throw new Mistake("Which reference? Add --ref with its number. questi refs lists them.");
        var take = PlayWanted(library, move, args);
        var reference = project.ReadReferences().Find(args.Whole("ref", 0, 1, int.MaxValue));
        var times = args.List("at") is { } exact ? ReadMoments(exact, project.OpenSource(reference), Comparison.MostFrames) : reference.Frames.Take(Comparison.MostFrames).ToList();
        var view = Arguments.Pick(View.All, v => v.Name, args.Text("view") ?? "right", "view");
        var (from, to) = (args.Number("from", 0), args.Number("to", take.Length));
        if (from < 0 || to > take.Length || from > to) throw new Mistake($"--from and --to must stay between 0 and {take.Length:0.000} s, with --from first.");
        var likeness = new Likeness(reference.Id, reference.Name, times, reference.Crop, [], new Angle(view.Yaw, view.Pitch, 1, 0, 0, 0));
        SaveComparison(args, move, take, new Target(null, from, to), likeness, args.Text("out") ?? Path.Combine(move.Folder, "sheets", $"compare_{reference.Id}.png"));
    }

    private static void SaveComparison(Arguments args, Move move, Take take, Target target, Likeness likeness, string wanted)
    {
        var path = PreparePath(wanted);
        var (picture, words) = move.Compare(take, target, likeness);
        picture.SavePng(path);
        if (args.Has("json"))
        {
            WriteJson(new { path, picture.Width, picture.Height, words, note = take.Body.Note });
            return;
        }
        Console.WriteLine(path);
        Console.WriteLine($"{picture.Width} x {picture.Height} pixels. Top: the reference. Bottom: {take.Title}.");
        foreach (var line in words) Console.WriteLine(line);
        if (take.Body.Note.Length > 0) Console.WriteLine(take.Body.Note);
    }

    private static IReadOnlyList<double> ReadMoments(IReadOnlyList<string> exact, FrameSource source, int most)
    {
        var times = exact.Select(t => Arguments.ToNumber(t, "at")).ToList();
        if (times.Count == 0 || times.Count > most) throw new Mistake($"--at needs 1 to {most} times.");
        if (times.Any(t => t < 0 || t > source.Length)) throw new Mistake($"--at must stay between 0 and {source.Length:0.000} s.");
        return times.Select(source.Snap).Distinct().Order().ToList();
    }

    private static string PreparePath(string wanted)
    {
        var path = Path.GetFullPath(wanted);
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new Mistake("--out must end with .png.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static (Take Take, string Body, Move? Move) ChooseTake(Library library, Arguments args)
    {
        if (args.Words.Count == 0 && FindProject(library, args) is { } project)
        {
            if (args.Has("while") || args.Has("body") || args.Has("holding"))
                throw new Mistake("A move in a project has its own body and object. Leave out --while, --body and --holding.");
            var chosen = NeedMove(project, args);
            var about = chosen.Description;
            var kind = about.From is null && chosen.LatestVersion == Move.FirstVersion && !args.Has("draft") ? ", empty pose so far" : "";
            return (PlayWanted(library, chosen, args), $"{about.Body}, holding {about.Holding.ToLowerInvariant()}{kind}", chosen);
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
            if (times.Count is 0 or > 24) throw new Mistake("--at needs 1 to 24 times.");
            if (times[0] < 0 || times[^1] > take.Length) throw new Mistake($"--at must stay between 0 and {take.Length:0.000} s.");
            return times;
        }
        var from = args.Number("from", comment?.Target.From ?? 0);
        var to = args.Number("to", comment?.Target.To ?? take.Length);
        if (from < 0 || to > take.Length || from >= to) throw new Mistake($"--from and --to must stay between 0 and {take.Length:0.000} s, with --from first.");
        var count = args.Whole("frames", usual, 1, 24);
        return args.Has("even") ? Moments.Even(from, to, count) : Moments.WhereItMoves(take, from, to, count);
    }

    private static Project? FindProject(Library library, Arguments args)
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

    private static Project NeedProject(Library library, Arguments args)
    {
        if (FindProject(library, args) is { } project) return project;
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
            : throw new Mistake($"Which move? Add --move. The project has: {string.Join(", ", moves.Select(m => Path.GetFileName(m)))}.");
    }

    private static Comment? ChooseComment(Arguments args, Move? move)
    {
        if (!args.Has("comment")) return null;
        if (move is null) throw new Mistake("--comment needs a project.");
        return move.ReadNotes().Find(args.Whole("comment", 0, 1, int.MaxValue));
    }

    private static string? DefaultPath(Move? move, Comment? comment) => move is null ? null
        : Path.Combine(move.Folder, "sheets", comment is null ? "sheet.png" : $"comment_{comment.Id}.png");

    private static void WriteGoals(Project project, Move? move)
    {
        if (project.Description.Goal.Length > 0) Console.WriteLine($"Goal of the project: {project.Description.Goal}");
        if (move is { Description.Goal.Length: > 0 }) Console.WriteLine($"Goal of the move: {move.Description.Goal}");
    }

    private static bool IsEmpty(Move move) => move.Description.From is null && move.LatestVersion == Move.FirstVersion;

    private static int CountOpen(Move move) => move.ReadNotes().Comments.Count(c => c.State == CommentState.Open);

    private static string CommentCount(int count) => $"{count} open {(count == 1 ? "comment" : "comments")}";

    private static Take PlayWanted(Library library, Move move, Arguments args)
    {
        if (!args.Has("draft")) return move.Play(library, args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : null);
        if (args.Has("version")) throw new Mistake("Choose --draft or --version, not both.");
        return move.PlayDraft(library);
    }

    private static string Which(Arguments args, Move move) =>
        args.Has("draft") ? "draft" : $"version {(args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : move.LatestVersion)}";

    private static void StartDraft(Arguments args)
    {
        var library = Library.Load();
        var move = NeedMove(NeedProject(library, args), args);
        if (File.Exists(move.DraftPath) && !args.Has("fresh"))
        {
            Console.WriteLine(move.DraftPath);
            Console.WriteLine("This draft exists already and was left as it is. Add --fresh to start over from the saved version.");
            return;
        }
        var version = args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : move.LatestVersion;
        var animation = move.StartDraft(library, version, args.Has("length") ? args.Number("length", 1) : null);
        Console.WriteLine(move.DraftPath);
        Console.WriteLine($"{move.Description.Name}, from version {version}: {animation.Poses.Count} {(animation.Poses.Count == 1 ? "pose" : "poses")}, {animation.Length:0.000} s. Change the file, then look at it with --draft. questi animate explains it.");
        if (animation.Poses.Count > 12) Console.WriteLine("Many poses, because the original has fine detail. For a bigger change, keep the few that matter and delete the rest.");
    }

    private static void Save(Arguments args)
    {
        var library = Library.Load();
        var move = NeedMove(NeedProject(library, args), args);
        if (args.Text("by") is not { } by || args.Text("changes") is not { } changes)
            throw new Mistake("Write: questi save --by \"your name and model\" --changes \"what is different\"");
        var version = move.SaveVersion(library, move.ReadDraft(), by, changes);
        File.Delete(move.DraftPath);
        Console.WriteLine($"{move.Description.Name} is now version {version}. The user sees it right away.");
        WriteFindings(new MotionCheck(move.Play(library, version), library.Limits, move.GoodParts(library)).Run());
        var open = CountOpen(move);
        if (open > 0) Console.WriteLine($"{CommentCount(open)} still to answer with questi reply.");
    }

    private static void ListVersions(Arguments args)
    {
        var move = NeedMove(NeedProject(Library.Load(), args), args);
        var versions = move.FindVersions().Select(n => (Number: n, Animation: move.ReadVersion(n))).ToList();
        var first = move.Description.From is null ? "Empty pose" : $"Imported from {move.Description.From}";
        if (args.Has("json")) WriteJson(versions.Select(v => new { v.Number, by = v.Animation?.By, changes = v.Animation?.Changes ?? first, saved = v.Animation?.Saved }));
        else foreach (var (number, animation) in versions) Console.WriteLine($"Version {number}" + (animation is null ? $": {first}" : $", {animation.By}: {animation.Changes}"));
    }

    private static void ListProjects(Arguments args)
    {
        var library = Library.Load();
        var projects = library.FindProjects().Select(Project.Open).Select(p => (Project: p, Moves: p.ReadMoves())).ToList();
        if (args.Has("json")) WriteJson(projects.Select(p => new { p.Project.Description.Name, p.Project.Folder, moves = p.Moves.Count, open = p.Moves.Sum(CountOpen) }));
        else if (projects.Count == 0) Console.WriteLine($"No projects in {library.ProjectsFolder}. The user makes them in the window.");
        else
            foreach (var (project, moves) in projects)
                Console.WriteLine($"{project.Description.Name}, {moves.Count} {(moves.Count == 1 ? "move" : "moves")}, {CommentCount(moves.Sum(CountOpen))}, {project.Folder}");
    }

    private static void ListMoves(Arguments args)
    {
        var project = NeedProject(Library.Load(), args);
        var moves = project.ReadMoves();
        if (args.Has("json"))
        {
            WriteJson(moves.Select(m => new { m.Description.Name, m.Description.Goal, m.Folder, version = m.LatestVersion, empty = IsEmpty(m), open = CountOpen(m) }));
            return;
        }
        Console.WriteLine($"{project.Description.Name}: {moves.Count} {(moves.Count == 1 ? "move" : "moves")}");
        WriteGoals(project, null);
        foreach (var move in moves)
        {
            Console.WriteLine($"{move.Description.Name}, {CommentCount(CountOpen(move))}" + (IsEmpty(move) ? ", empty pose so far" : $", version {move.LatestVersion}") + $", --move {Path.GetFileName(move.Folder)}");
            if (move.Description.Goal.Length > 0) WriteIndented(move.Description.Goal);
        }
    }

    private static void AddMove(Arguments args)
    {
        var library = Library.Load();
        var project = NeedProject(library, args);
        if (args.Words.Count == 0) throw new Mistake("What is the move called? Write: questi new \"Kick\"");
        var last = project.ReadMoves().OrderBy(m => Directory.GetCreationTimeUtc(m.Folder)).LastOrDefault()?.Description;
        var body = args.Text("body") is null && last is not null && library.Bodies.FirstOrDefault(b => b.Name == last.Body) is { } same ? same
            : args.Text("body") is { } name ? Arguments.Pick(library.Bodies, b => b.Name, name, "body") : library.Bodies[0];
        var ways = library.WaysToHold(body);
        var held = args.Text("holding") is { } thing ? Arguments.Pick(ways, w => w.Name, thing, "object").Name
            : ways.Any(w => w.Name == last?.Holding) ? last!.Holding : ways[0].Name;
        var move = project.AddMove(new MoveDescription(
            string.Join(' ', args.Words).Trim(), args.Text("goal")?.Trim() ?? "", null, null, body.Name, held, args.Number("length", last?.Length ?? 1)));
        Console.WriteLine($"{move.Description.Name} was added, {move.Description.Length:0.000} s, {body.Name}, holding {held.ToLowerInvariant()}. It shows an empty pose.");
        Console.WriteLine(move.Folder);
    }

    private static void ShowComments(Arguments args)
    {
        var library = Library.Load();
        var project = NeedProject(library, args);
        var moves = args.Has("move") ? [NeedMove(project, args)] : project.ReadMoves();
        var all = moves.Select(move =>
        {
            var notes = move.ReadNotes();
            var sent = notes.Comments.Where(c => c.State != CommentState.Draft).ToList();
            var shown = sent.Where(c => args.Has("all") || c.State == CommentState.Open).ToList();
            return (Move: move, Notes: notes, Shown: shown, Others: sent.Count - shown.Count);
        }).ToList();
        if (args.Has("json"))
        {
            WriteJson(new
            {
                project = project.Folder,
                project.Description.Goal,
                moves = all.Select(m => new
                {
                    m.Move.Description.Name, m.Move.Description.Goal, m.Move.Folder,
                    comments = m.Shown.Select(c => new
                    {
                        c.Id, c.Version, c.Round, state = c.State.ToString().ToLowerInvariant(), c.Target.Part, c.Target.From, c.Target.To, c.Text,
                        drawn = c.Drawing?.Words, picture = c.Drawing is null ? null : m.Move.PictureOf(c, m.Move.Play(library, c.Version)),
                        copy = c.Likeness is null ? null : m.Move.LikenessInWords(c, m.Move.Play(library, c.Version)),
                        comparison = c.Likeness is null ? null : m.Move.ComparisonOf(c, m.Move.Play(library, c.Version)),
                        replies = c.Replies.Select(r => new { r.By, r.Text }),
                    }),
                    good = m.Notes.Good.Select(g => new { g.Id, g.Version, g.Target.Part, g.Target.From, g.Target.To, g.Text }),
                }),
            });
            return;
        }
        var (others, drafts) = (all.Sum(m => m.Others), all.Sum(m => m.Notes.Drafts));
        Console.WriteLine($"{project.Description.Name}: {all.Sum(m => m.Shown.Count)} {(args.Has("all") ? "in total" : "open")}"
            + (others > 0 ? $", {others} answered or closed (--all shows them)" : "") + (drafts > 0 ? $". The user is writing {drafts} more" : ""));
        WriteGoals(project, null);
        foreach (var (move, notes, shown, _) in all.Where(m => m.Shown.Count > 0))
        {
            Console.WriteLine();
            Console.WriteLine($"== {move.Description.Name}, version {move.LatestVersion} ==");
            if (move.Description.Goal.Length > 0) Console.WriteLine($"Goal of the move: {move.Description.Goal}");
            foreach (var comment in shown) WriteComment(move, comment, move.Play(library, comment.Version));
            if (notes.Good.Count > 0)
            {
                Console.WriteLine("Good, do not change:");
                foreach (var good in notes.Good) WriteIndented(good.Target.InWords + (good.Text.Length > 0 ? $". {good.Text}" : ""));
            }
            if (move.LatestVersion > shown.Min(c => c.Version)) Console.WriteLine("Some comments are about an older version. Check whether they still apply.");
            var which = $"--project \"{project.Folder}\" --move {Path.GetFileName(move.Folder)}";
            Console.WriteLine($"See one: {library.Tool} sheet {which} --comment {shown[0].Id}");
            Console.WriteLine($"Answer one: {library.Tool} reply {shown[0].Id} \"what you changed\" {which}");
        }
    }

    private static void WriteComment(Move move, Comment comment, Take take)
    {
        Console.WriteLine($"Comment {comment.Id}, {comment.State.ToString().ToLowerInvariant()}, version {comment.Version}: {comment.Target.InWords}");
        if (comment.Text.Length > 0) WriteIndented(comment.Text);
        if (comment.Drawing is { } drawing)
        {
            foreach (var line in drawing.Words) WriteIndented($"Drawn: {line}");
            WriteIndented($"Picture, if the words are not enough: {move.PictureOf(comment, take)}");
        }
        if (comment.Likeness is not null)
        {
            foreach (var line in move.LikenessInWords(comment, take)) WriteIndented(line);
            WriteIndented($"Reference and ours in one picture: {move.ComparisonOf(comment, take)}");
        }
        foreach (var reply in comment.Replies) WriteIndented($"{(reply.By == Reply.Ai ? "AI" : "User")}: {reply.Text}");
    }

    private static void Answer(Arguments args)
    {
        if (args.Words.Count == 0 || !int.TryParse(args.Words[0], out var id)) throw new Mistake("Which comment? Write: questi reply 3 \"what you changed\"");
        if (args.Has("file") == args.Words.Count > 1 || args.Words.Count > 2)
            throw new Mistake("Give the answer once: in quotation marks after the number, or with --file.");
        var text = args.Text("file") is { } file ? File.ReadAllText(file) : args.Words[1];
        var move = NeedMove(NeedProject(Library.Load(), args), args);
        move.ChangeNotes(n => n.AnswerByAi(id, text));
        Console.WriteLine($"Comment {id} of {move.Description.Name} is answered. The user decides whether to close it.");
    }

    private static void WriteIndented(string text)
    {
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n')) Console.WriteLine($"  {line}");
    }

    private static void WriteTable(IReadOnlyList<double> times, List<(string Name, List<string> Cells)> columns)
    {
        var widths = columns.Select(c => Math.Max(c.Name.Length, c.Cells.Max(x => x.Length)) + 2).ToList();
        Console.WriteLine("time " + string.Concat(columns.Select((c, i) => c.Name.PadLeft(widths[i]))));
        for (var row = 0; row < times.Count; row++)
            Console.WriteLine($"{times[row]:0.000}" + string.Concat(columns.Select((c, i) => c.Cells[row].PadLeft(widths[i]))));
    }

    private static string Place(Vector3 p) => $"{Tenth(p.X):0.0} {Tenth(p.Y):0.0} {Tenth(p.Z):0.0}";

    private static double Tenth(double number) => Math.Round(number, 1) + 0.0;

    private static double Round(double number) => Math.Round(number, 3);

    private static void WriteJson(object value) =>
        Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
