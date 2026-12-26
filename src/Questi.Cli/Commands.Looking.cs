using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands
{
    private static readonly IReadOnlyList<View> UsualViews = new[] { "front", "right", "top" }.Select(n => View.All.First(v => v.Name == n)).ToList();

    public Answer Info(Arguments args)
    {
        if (args.Words.Count == 0 && !args.Has("project") && FindProject(args) is null) return ListEverything(args);
        var (take, body, move) = ChooseTake(args);
        take = move.Shown(library, take);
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
                    project = move.Project.Folder,
                    projectGoal = move.Project.Description.Goal,
                    goal = move.Description.Goal,
                    anatomy = new { new Anatomy(take.Body).Trunk, new Anatomy(take.Body).Chains },
                    note = take.Body.Note,
                    length = Round(take.Length),
                    loops = take.Loops,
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
        say.Line($"Move: {move.Description.Name}, {Which(args, move)}, in {move.Folder}");
        WriteGoals(say, move.Project, move);
        say.Line($"Open comments: {CountOpen(move)}");
        say.Line($"Body: {body}");
        WriteBody(say, move);
        if (take.Body.Note.Length > 0) say.Line($"Note: {take.Body.Note}");
        say.Line($"Length: {take.Length:0.000} s at {Take.FrameRate:0} frames per second");
        foreach (var repeat in take.Repeats) say.Line($"Repeat: {repeat.InWords}");
        if (take.Loops) say.Line("Loops: its end runs into its start");
        if (Travel.OfRound(take) is { } travel) say.Line($"Travels: {travel.InWords}");
        foreach (var stretch in take.Stretches) say.Line($"Stretch: {stretch.Name} from {stretch.From:0.000} to {stretch.To:0.000} s");
        foreach (var stand in take.Planted) say.Line($"Planted: {stand.Part} from {stand.From:0.000} to {stand.To:0.000} s{(stand.Toes ? ", on its toes" : "")}{(stand.Carries ? ", carries the body" : "")}");
        foreach (var hold in take.ObjectHolds) say.Line($"Object: {hold.Object} from {hold.From:0.000} s, {hold.InWords}");
        foreach (var thrown in take.ObjectTracks.SelectMany(t => t.Flights().Select(f => InWords(f, t)))) say.Line(thrown);
        foreach (var flight in take.Flights)
            say.Line($"Flight: {flight.From:0.000} to {flight.To:0.000} s, {flight.Height:0.00} high, takes off at {flight.TakeOffSpeed:0.#}/s, lands at {flight.LandingSpeed:0.#}/s");
        foreach (var ride in take.Carried) say.Line($"Carried: {ride.Name} from {ride.From:0.000} to {ride.To:0.000} s, {ride.InWords}");
        foreach (var reach in take.Reaches)
        {
            var most = take.Times(Take.FrameRate).Where(t => t >= reach.From && t <= reach.To).Select(t => take.Missing(reach.Point, t)).DefaultIfEmpty().Max();
            say.Line($"Reach: {reach.Point} from {reach.From:0.000} to {reach.To:0.000} s, {reach.InWords}{(reach.Carries ? ", carries the body" : "")}, {(most > MotionCheck.SmallMissOn(take.Body) ? $"misses by up to {most:0.00}" : "gets there")}");
        }
        foreach (var turn in take.Turns)
        {
            var most = take.Times(Take.FrameRate).Where(t => t >= turn.From && t <= turn.To).Select(t => take.MissingTurn(turn.Point, t)).DefaultIfEmpty().Max();
            say.Line($"Turn: {turn.Point} from {turn.From:0.000} to {turn.To:0.000} s, {turn.InWords}, {(most > MotionCheck.SmallTurnMiss ? $"misses by up to {most:0} degrees" : "gets there")}");
        }
        say.Line($"Ends in the pose it starts with: {(summary.EndsWhereItStarts ? "yes" : "no")}");
        say.Line(take.Floor is null ? "Floor: none, the body is in the air" : $"Floor: {-take.Floor.Value:0.0} below the middle of the body");
        say.Line();
        say.Line("Places, measured from the middle of the body: right, up, forward");
        WriteTable(say, times, summary.Tracks.Select(t => (t.Name, t.Places.Select(Place).ToList())).ToList());
        if (args.Has("joints"))
        {
            say.Line();
            say.Line("Where each joint turns, the same way");
            var worlds = times.Select(take.Place).ToList();
            foreach (var joint in take.Body.Joints) say.Indented($"{joint.Part}: {string.Join(" | ", worlds.Select(w => Place((w[joint.Parent] * joint.C0).Position)))}");
        }
        say.Line();
        say.Line("Turned to its own left (minus is right) / leaned back (minus is forward), in degrees");
        WriteTable(say, times, summary.Facings.Select(f => (f.Part, f.LeftTurn.Zip(f.BackwardLean, (l, b) => $"{Math.Round(l) + 0.0:0} / {Math.Round(b) + 0.0:0}").ToList())).ToList());
        say.Line();
        say.Line("Fastest: " + string.Join(", ", summary.Tracks.OrderByDescending(t => t.TopSpeed)
            .Select(t => $"{t.Name} {t.TopSpeed:0}/s at {t.TopSpeedAt:0.000}")));
        return say;
    }

    private static string InWords(ObjectFlight flight, ObjectTrack track)
    {
        string Limbs(double time) => string.Join(" and ", track.LimbsAt(time));
        var way = flight.Leaving;
        var end = flight.IsFree ? flight.HitsTheFloor ? $"stops on the floor at {flight.To:0.000} s" : "still flies when it ends"
            : flight.Catcher is not null ? $"caught by {Limbs(flight.To)} at {flight.To:0.000} s" : $"arrives at {flight.To:0.000} s";
        return $"Throw: {flight.Object} leaves {(flight.Thrower is null ? "its place" : Limbs(flight.From - 1e-4))} at {flight.From:0.000} s with {way.Length():0.#}/s (right {way.X:0.#}, up {way.Y:0.#}, forward {-way.Z:0.#}), rises {flight.Rises:0.00}, {end}";
    }

    private Answer ListEverything(Arguments args)
    {
        if (args.Has("json"))
            return new Answer { Data = new { bodies = library.Bodies.Select(b => b.Name), objects = library.Objects.Select(o => o.Name), library.Problems } };
        var say = new Answer();
        say.Line($"Bodies: {(library.Bodies.Count == 0 ? "none yet, import one" : string.Join(", ", library.Bodies.Select(b => b.Name)))}");
        say.Line("Objects: " + string.Join(", ", library.Objects.Select(o => o.Name)));
        foreach (var problem in library.Problems) say.Line($"Problem: {problem}");
        return say;
    }

    public Answer Check(Arguments args)
    {
        var (take, body, move) = ChooseTake(args);
        if (args.Has("loop")) take = take with { Loops = true };
        var (findings, fromBase, below) = move.Check(library, take);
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
                    fromBase = below is null ? null : new { move = below.Description.Name, findings = fromBase.Select(f => f.Text) },
                },
            };
        }
        var say = new Answer();
        say.Line($"{take.Title}, {body}");
        if (Travel.OfRound(take) is { } travel) say.Line($"Travels: {travel.InWords}");
        WriteFindings(say, findings);
        WriteFromBase(say, fromBase, below);
        if (!args.Has("draft") && !args.Has("version") && move.SinceBasesChanged(library) is { } after) WriteAfterChange(say, after);
        foreach (var without in take.Body.Everyone.Select(m => m.Body).DistinctBy(b => b.Name).Where(b => b.Limits.IsEmpty)) say.Line(WithoutLimits(without));
        return say;
    }

    private void WriteMistakes(Answer say, Take take, Move move)
    {
        var (findings, fromBase, below) = move.Check(library, take);
        WriteFindings(say, findings);
        WriteFromBase(say, fromBase, below);
    }

    private static void WriteFromBase(Answer say, IReadOnlyList<Finding> findings, Move? below)
    {
        if (below is null || findings.Count == 0) return;
        say.Line($"Already in {below.Description.Name}, not caused here:");
        foreach (var text in findings.Select(f => f.Text).Distinct()) say.Indented(text);
    }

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
        var alone = move.Shown(library, take);
        var plain = !new[] { "at", "frames", "from", "to", "views", "cell", "close", "even", "trail", "zoom" }.Any(args.Has);
        if (plain && comment?.Likeness is { } likeness)
            return DrawComparison(args, move, alone, comment.Target, likeness, args.Text("out") ?? DefaultPath(move, comment));
        if (plain && comment?.Drawing is { } drawing) return RedrawDrawing(args, move, comment, drawing, alone, body);
        var times = ChooseTimes(args, alone, 6, comment);
        var given = args.List("views")?.Select(v => Arguments.Pick(View.All, a => a.Name, v, "view")).ToList();
        if (given is { Count: 0 }) throw new Mistake($"{args.Say("views")} needs at least one name, such as front.");
        var cell = args.Whole("cell", Math.Min(256, 1560 / times.Count), 64, 1024);
        var path = PicturePath(args.Text("out") ?? DefaultPath(move, comment));
        var layering = take.Layers ?? move.ReadLayering();
        take = move.Layered(library, take);
        var worlds = times.Select(take.Place).ToList();
        var wanted = args.List("zoom") is { } names && names is not ["none"] ? Zoom.On(take.Body, names) : null;
        var bySelf = given is null && !args.Has("zoom") && !args.Has("close") && comment is not null ? Zoom.OnEachSmall(take.Body, comment.Target.AllParts) : [];
        IReadOnlyList<(View View, Zoom? Zoom)> rows = given?.Select(v => (v, wanted)).ToList()
            ?? (bySelf.Count > 0 ? [(UsualViews[0], null), .. bySelf.SelectMany(z => z.ClearViews(worlds, bySelf.Count > 1 ? 1 : 2).Select(v => (v, (Zoom?)z)))]
            : (wanted?.ClearViews(worlds, 3) ?? UsualViews).Select(v => (v, wanted)).ToList());
        var views = rows.Select(r => r.View).ToList();
        var trails = wanted is not null && !args.Has("trail") ? [] : ChooseTrails(args, take, times);
        var sheet = Sheet.Draw(take, times, views, cell, args.Has("close"), comment?.Target.AllParts, trails, rows.Select(r => r.Zoom).ToList());
        var hidden = rows.Where(r => r.Zoom is not null).Distinct().SelectMany(r => r.Zoom!.HardlySeen(worlds, r.View).Select(i => (Row: r, Time: times[i]))).ToList();
        if (args.Has("json"))
        {
            return new Answer
            {
                File = path, Picture = sheet,
                Data = new { path, sheet.Width, sheet.Height, times = times.Select(Round), views = views.Select(v => v.Name), zoom = rows.Select(r => r.Zoom?.Names),
                    hardlySeen = hidden.Select(h => new { part = h.Row.Zoom!.Names[0], view = h.Row.View.Name, time = Round(h.Time) }), trails = trails.Select(t => new { t.Name, color = t.ColorName, t.FramesPerDot }), note = take.Body.Note },
            };
        }
        var say = new Answer { File = path, Picture = sheet };
        say.Line($"{take.Title}, {body}, {sheet.Width} x {sheet.Height} pixels");
        say.Line($"Columns: {string.Join(", ", times.Select(t => $"{t:0.000}"))} s. Rows: {string.Join(", ", views.Select(v => v.Name))}.");
        foreach (var zoom in rows.Select(r => r.Zoom).OfType<Zoom>().Distinct())
            say.Line($"Zoomed on {string.Join(", ", zoom.Names)}{(rows.All(r => r.Zoom is not null) ? "" : $" in row {string.Join(" and ", rows.Select((r, i) => (r.Zoom, Row: i + 1)).Where(r => r.Zoom == zoom).Select(r => r.Row))}")}. Every column follows it, so its way does not show there.");
        foreach (var view in hidden.GroupBy(h => h.Row))
            say.Line($"{view.Key.Zoom!.Names[0]} is hardly seen from {view.Key.View.Name} at {string.Join(", ", view.Select(h => $"{h.Time:0.000}"))} s: something is in front of it, or it is seen from its thin side.");
        if (trails.Count > 0)
        {
            var every = trails[0].FramesPerDot == 1 ? "one dot per frame" : $"one dot every {trails[0].FramesPerDot} frames";
            say.Line($"Trails since the first column, {every}, wide gaps are fast: {string.Join(", ", trails.Select(t => $"{t.ColorName} {t.Name}, fastest {t.Fastest.Speed:0.#}/s at {t.Fastest.At:0.00}"))}.");
        }
        if (!layering.IsUsual) say.Line($"Layers: {layering.InWords}.");
        if (wanted is null && comment?.Target.Named is { } marked) say.Line($"{marked} has a red outline and is lighter{(bySelf.Count == 0 ? "" : " in the first row")}, because comment {comment.Id} is about it.");
        if (take.Stretches.Count > 0) say.Line("A red label means the frame is inside the stretch named on it.");
        if (take.Body.Note.Length > 0) say.Line(take.Body.Note);
        return say;
    }

    private static IReadOnlyList<Trail> ChooseTrails(Arguments args, Take take, IReadOnlyList<double> times)
    {
        if (args.List("trail") is not { } names) return times.Count < 2 ? [] : Trail.OfFurthest(take, times[0], times[^1]);
        if (names is ["none"]) return [];
        if (names.Count is 0 or > Trail.Most) throw new Mistake($"{args.Say("trail")} needs 1 to {Trail.Most} points, or none.");
        if (times.Count < 2) throw new Mistake($"{args.Say("trail")} needs at least two moments.");
        return Trail.Of(take, times[0], times[^1], names);
    }

    private static Answer RedrawDrawing(Arguments args, Move move, Comment comment, Drawing drawing, Take take, string body)
    {
        var path = PicturePath(args.Text("out") ?? DefaultPath(move, comment));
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
