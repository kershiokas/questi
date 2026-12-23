using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands
{
    public Answer Info(Arguments args)
    {
        if (args.Words.Count == 0 && FindProject(args) is null) return ListEverything(args);
        var (take, body, move) = ChooseTake(args);
        var comment = ChooseComment(args, move);
        var times = ChooseTimes(args, take, 8, comment);
        var summary = Summary.Of(take, times);
        if (args.Has("json"))
        {
            return new Answer
            {
                Data = new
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
                },
            };
        }
        var say = new Answer();
        say.Line(take.Title);
        if (move is not null)
        {
            say.Line($"Move: {move.Description.Name}, {Which(args, move)}, in {move.Folder}");
            WriteGoals(say, move.Project, move);
            say.Line($"Open comments: {CountOpen(move)}");
        }
        say.Line($"Body: {body}");
        if (take.Body.Note.Length > 0) say.Line($"Note: {take.Body.Note}");
        say.Line($"Length: {take.Length:0.000} s at {Take.FrameRate:0} frames per second");
        foreach (var stretch in take.Stretches) say.Line($"Stretch: {stretch.Name} from {stretch.From:0.000} to {stretch.To:0.000} s");
        foreach (var stand in take.Planted) say.Line($"Planted: {stand.Part} from {stand.From:0.000} to {stand.To:0.000} s{(stand.Toes ? ", on its toes" : "")}");
        say.Line($"Ends in the pose it starts with: {(summary.EndsWhereItStarts ? "yes" : "no")}");
        say.Line(take.Floor is null ? "Floor: none, the body is in the air" : $"Floor: {-take.Floor.Value:0.0} below the middle of the body");
        say.Line();
        say.Line("Places, measured from the middle of the body: right, up, forward");
        WriteTable(say, times, summary.Tracks.Select(t => (t.Name, t.Places.Select(Place).ToList())).ToList());
        say.Line();
        say.Line("Turned to its own left (minus is right) / leaned back (minus is forward), in degrees");
        WriteTable(say, times, summary.Facings.Select(f => (f.Part, f.LeftTurn.Zip(f.BackwardLean, (l, b) => $"{Math.Round(l) + 0.0:0} / {Math.Round(b) + 0.0:0}").ToList())).ToList());
        say.Line();
        say.Line("Fastest: " + string.Join(", ", summary.Tracks.OrderByDescending(t => t.TopSpeed)
            .Select(t => $"{t.Name} {t.TopSpeed:0}/s at {t.TopSpeedAt:0.000}")));
        return say;
    }

    private Answer ListEverything(Arguments args)
    {
        var moves = library.Moves.Select(m => new { m.Name, Length = Round(m.Length), While = m.Scenes.Select(s => s.Name).ToArray() }).ToList();
        if (args.Has("json"))
            return new Answer { Data = new { moves, bodies = library.Bodies.Select(b => b.Name), objects = library.Objects.Select(o => o.Name), library.Problems } };
        var say = new Answer();
        say.Line("Moves:");
        foreach (var move in moves) say.Line($"  {move.Name}, {move.Length:0.000} s, while {string.Join(", ", move.While)}");
        say.Line("Bodies: " + string.Join(", ", library.Bodies.Select(b => b.Name)));
        say.Line("Objects: " + string.Join(", ", library.Objects.Select(o => o.Name)));
        say.Line("The first of each is used when nothing is chosen.");
        foreach (var problem in library.Problems) say.Line($"Problem: {problem}");
        return say;
    }

    public Answer Check(Arguments args)
    {
        var (take, body, move) = ChooseTake(args);
        var findings = FindMistakes(take, move);
        if (args.Has("json"))
        {
            return new Answer
            {
                Data = new
                {
                    title = take.Title,
                    body,
                    findings = findings.Select(f => new
                    {
                        level = f.Level.ToString().ToLowerInvariant(), f.Kind, f.Part,
                        from = Round(f.From), to = Round(f.To), worstAt = Round(f.WorstAt), amount = Round(f.Amount), f.Text,
                    }),
                },
            };
        }
        var say = new Answer();
        say.Line($"{take.Title}, {body}");
        WriteFindings(say, findings);
        return say;
    }

    private IReadOnlyList<Finding> FindMistakes(Take take, Move? move) => new MotionCheck(take, library.Limits, move?.GoodParts(library)).Run();

    private static void WriteFindings(Answer say, IReadOnlyList<Finding> findings)
    {
        var problems = findings.Count(f => f.Level == Level.Problem);
        say.Line($"{Count(problems, "problem")}, {findings.Count - problems} to look at");
        foreach (var f in findings)
            say.Line($"{(f.Level == Level.Problem ? "PROBLEM" : "LOOK   ")} {f.From:0.000} to {f.To:0.000} s, worst at {f.WorstAt:0.000}: {f.Text}");
    }

    public Answer DrawSheet(Arguments args)
    {
        var (take, body, move) = ChooseTake(args);
        var comment = ChooseComment(args, move);
        var plain = !new[] { "at", "frames", "from", "to", "views", "cell", "close", "even" }.Any(args.Has);
        if (plain && comment?.Likeness is { } likeness)
            return DrawComparison(args, move!, take, comment.Target, likeness, args.Text("out") ?? DefaultPath(move, comment)!);
        if (plain && comment?.Drawing is { } drawing) return RedrawDrawing(args, move!, comment, drawing, take, body);
        var times = ChooseTimes(args, take, 6, comment);
        var views = (args.List("views") ?? ["front", "right", "top"]).Select(v => Arguments.Pick(View.All, a => a.Name, v, "view")).ToList();
        if (views.Count == 0) throw new Mistake($"{args.Say("views")} needs at least one name, such as front.");
        var cell = args.Whole("cell", Math.Min(256, 1560 / times.Count), 64, 1024);
        var path = PicturePath(args.Text("out") ?? DefaultPath(move, comment) ?? Path.Combine("sheets", string.Join('_', take.Title.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant() + ".png"));
        var sheet = Sheet.Draw(take, times, views, cell, args.Has("close"), comment?.Target.Part);
        if (args.Has("json"))
        {
            return new Answer
            {
                File = path, Picture = sheet,
                Data = new { path, sheet.Width, sheet.Height, times = times.Select(Round), views = views.Select(v => v.Name), note = take.Body.Note },
            };
        }
        var say = new Answer { File = path, Picture = sheet };
        say.Line($"{take.Title}, {body}, {sheet.Width} x {sheet.Height} pixels");
        say.Line($"Columns: {string.Join(", ", times.Select(t => $"{t:0.000}"))} s. Rows: {string.Join(", ", views.Select(v => v.Name))}.");
        if (take.Body.Blades.Any()) say.Line("The yellow line is the way the blade tip has come since the first column.");
        if (comment?.Target.Part is { } marked) say.Line($"{marked} has a red outline and is lighter, because comment {comment.Id} is about it.");
        if (take.Stretches.Count > 0) say.Line("A red label means the frame is inside the stretch named on it.");
        if (take.Body.Note.Length > 0) say.Line(take.Body.Note);
        return say;
    }

    private static Answer RedrawDrawing(Arguments args, Move move, Comment comment, Drawing drawing, Take take, string body)
    {
        var path = PicturePath(args.Text("out") ?? DefaultPath(move, comment)!);
        var (picture, angles) = DrawingSheet.Draw(take, drawing);
        if (args.Has("json"))
        {
            return new Answer
            {
                File = path, Picture = picture,
                Data = new { path, picture.Width, picture.Height, time = Round(drawing.Time), angles, drawn = drawing.Words, note = take.Body.Note },
            };
        }
        var say = new Answer { File = path, Picture = picture };
        say.Line($"{take.Title}, {body}, {picture.Width} x {picture.Height} pixels, at {drawing.Time:0.000} s");
        say.Line($"Angles: {string.Join(", ", angles)}.");
        say.Line("Pink is what the user drew. In the other angles a pink dot marks where the drawing starts on the body.");
        if (drawing.Goal is not null) say.Line("The pink arrow in the other angles is worked out from the two drawn arrows.");
        foreach (var line in drawing.Words) say.Line($"Drawn: {line}");
        if (take.Body.Note.Length > 0) say.Line(take.Body.Note);
        return say;
    }
}
