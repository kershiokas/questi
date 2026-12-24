using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands
{
    public Answer StartDraft(Arguments args)
    {
        var move = NeedMove(NeedProject(args), args);
        var say = new Answer { File = move.DraftPath };
        if (move.HasDraft && !args.Has("fresh"))
        {
            say.Line("This draft exists already and was left as it is. Add --fresh to start over from the saved version.");
            return say;
        }
        var version = args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : move.LatestVersion;
        var animation = move.StartDraft(library, version, args.Has("length") ? args.Number("length", 1) : null);
        say.Line($"{move.Description.Name}, from version {version}: {Describe(animation)}. Change the file, then look at it with --draft. questi animate explains it.");
        WarnAboutManyPoses(say, animation);
        WriteBody(say, move);
        return say;
    }

    public Answer ReadAnimation(Arguments args)
    {
        var move = NeedMove(NeedProject(args), args);
        if (args.Has("draft")) NeedDraft(move);
        var animation = args.Has("draft") ? move.ReadDraft() : move.ReadAsAnimation(library, args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : null);
        if (args.Has("length")) animation = animation.WithLength(args.Number("length", 1), move.Project.Gravity);
        animation = animation with { By = null, Changes = null, Saved = null };
        var say = new Answer();
        say.Line($"{move.Description.Name}, {Which(args, move)}: {Describe(animation)}.");
        WarnAboutManyPoses(say, animation);
        foreach (var wish in move.WishesInWords()) say.Line(wish);
        WriteBody(say, move);
        if (move.HasDraft && !args.Has("draft")) say.Line("There is also a draft that was not saved. try_animation replaces it.");
        say.Line();
        say.Line(animation.Write());
        return say;
    }

    public Answer KeepDraft(Arguments args, Animation animation)
    {
        var move = NeedMove(NeedProject(args), args);
        move.KeepDraft(library, animation);
        var say = new Answer();
        say.Line($"Kept as the draft of {move.Description.Name}. The user does not see it until save_version.");
        return say;
    }

    private static string Describe(Animation animation) => $"{Count(animation.Poses.Count, "pose")}, {animation.Length:0.000} s{(animation.Loop ? ", loops" : "")}";

    private static void WarnAboutManyPoses(Answer say, Animation animation)
    {
        if (animation.Poses.Count > 12) say.Line("Many poses, because the original has fine detail. For a bigger change, keep the few that matter and delete the rest.");
    }

    public Answer Save(Arguments args)
    {
        var move = NeedMove(NeedProject(args), args);
        if (args.Text("by") is not { } by || args.Text("changes") is not { } changes)
            throw new Mistake("Write: questi save --by \"your name and model\" --changes \"what is different\"");
        NeedDraft(move);
        var version = move.SaveVersion(library, move.ReadDraft(), by, changes);
        File.Delete(move.DraftPath);
        var say = new Answer();
        say.Line($"{move.Description.Name} is now version {version}. The user sees it right away.");
        WriteFindings(say, FindMistakes(move.Play(library, version), move));
        var open = CountOpen(move);
        if (open > 0) say.Line($"{CommentCount(open)} still to answer with {speech.Answers}.");
        return say;
    }

    public Answer Export(Arguments args)
    {
        if (args.Has("all")) return ExportAll(args);
        var move = NeedMove(NeedProject(args), args);
        if (args.Text("out") is { } wanted && !wanted.EndsWith(RobloxAnimation.Ending, StringComparison.OrdinalIgnoreCase)) throw new Mistake($"--out must end with {RobloxAnimation.Ending}.");
        int? version = args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : null;
        var say = new Answer();
        var file = move.Export(library, version, args.Has("loop"), args.Text("out") is { } path ? Path.GetFullPath(path) : null, args.Has("in-place"));
        foreach (var each in file.Others.Prepend(file))
        {
            say.Line(each.Path);
            WriteTravel(say, args, each);
        }
        foreach (var place in file.Places) say.Line(place);
        say.Line($"{move.Description.Name}, {Which(args, move)}, as a Roblox KeyframeSequence{(args.Has("loop") ? " that loops" : "")}. In Studio: Insert from File.");
        WriteObjects(say, file.Others.Prepend(file).SelectMany(f => f.Joints).ToList(), [move]);
        return say;
    }

    private static void WriteObjects(Answer say, IReadOnlyList<string> joints, IReadOnlyList<Move> moves)
    {
        if (joints.Count > 0) say.Line("Objects that the animation moves. Any model works, C1 is where it is gripped:");
        foreach (var joint in joints) say.Indented(joint);
        if (moves.Sum(m => m.ReadObjects().Objects.Count) > joints.Count) say.Line("Objects that stay in one limb are not part of it. Attach them there.");
    }

    private static void WriteTravel(Answer say, Arguments args, ExportedFile file)
    {
        if (!args.Has("in-place")) return;
        if (file.Travel is null) say.Line("It does not travel, so there is nothing to take out.");
        else
        {
            say.Line(file.Travel);
            say.Line("The body stays over its spot. The second file is a ModuleScript with the way along the ground: travel.at(time) and travel.distance, from where the root starts.");
        }
    }

    public Answer Import(Arguments args)
    {
        if (args.Words.Count != 1) throw new Mistake("Which file? Write: questi import animation.rbxmx");
        var project = NeedProject(args);
        var file = Path.GetFullPath(args.Words[0]);
        var clips = RobloxClip.Read(file);
        if (args.Has("name") && clips.Count > 1) throw new Mistake($"{args.Say("name")} is for one animation, the file has {clips.Count}.");
        var wanted = args.Text("body") is { } body ? Arguments.Pick(library.Bodies, b => b.Name, body, "body") : project.LastBody(library);
        var chosen = clips.Select(c => (Clip: c, Body: library.BodyFor(c, wanted))).ToList();
        if (args.Has("body") && chosen.FirstOrDefault(c => c.Body != wanted) is { Clip: { } foreign }) throw new Mistake($"{foreign.Name} does not fit {wanted!.Name}.");
        var say = new Answer();
        foreach (var (clip, on) in chosen)
        {
            var move = project.Import(library, clip, on, file, args.Text("name")?.Trim(), args.Text("goal")?.Trim() ?? "");
            say.Line($"{move.Description.Name} was imported, {clip.Length:0.000} s, {on.Name}, {speech.NameFor(move)}");
            if (clip.LeftOutOn(on) is { Length: > 0 } left) say.Indented(left);
        }
        return say;
    }

    private Answer ExportAll(Arguments args)
    {
        if (args.Has("move") || args.Has("version") || args.Has("out")) throw new Mistake("--all exports the newest version of every move. Leave out --move, --version and --out.");
        var project = NeedProject(args);
        var (empty, ready) = (project.ReadMoves().Where(m => m.IsEmpty).ToList(), project.ReadMoves().Where(m => !m.IsEmpty).ToList());
        if (ready.Count == 0) throw new Mistake($"{project.Description.Name} has only empty poses, nothing to export.");
        var say = new Answer();
        var joints = new List<string>();
        foreach (var file in project.ExportToRoblox(library, ready, args.Has("loop"), args.Has("in-place")))
        {
            say.Line(file.Path);
            WriteTravel(say, args, file);
            joints.AddRange(file.Joints.Except(joints).ToList());
            foreach (var place in file.Places) say.Line(place);
            say.Line($"{Count(file.Moves.Count, "move")} for {file.Body}: {string.Join(", ", file.Moves.Select(m => $"{m.Description.Name} version {m.LatestVersion}"))}.");
        }
        say.Line("Roblox KeyframeSequences. In Studio: right click the rig, Insert from File.");
        if (empty.Count > 0) say.Line($"Left out, empty pose so far: {string.Join(", ", empty.Select(m => m.Description.Name))}.");
        WriteObjects(say, joints, ready);
        return say;
    }

    public Answer ListVersions(Arguments args)
    {
        var move = NeedMove(NeedProject(args), args);
        var versions = move.FindVersions().Select(n => (Number: n, Animation: move.ReadVersion(n))).ToList();
        var first = move.Description.From is null ? "Empty pose" : $"Imported from {move.Description.From}";
        if (args.Has("json"))
            return new Answer { Data = versions.Select(v => new { v.Number, by = v.Animation?.By, changes = v.Animation?.Changes ?? first, saved = v.Animation?.Saved }) };
        var say = new Answer();
        foreach (var (number, animation) in versions) say.Line($"Version {number}" + (animation is null ? $": {first}" : $", {animation.By}: {animation.Changes}"));
        return say;
    }

    public Answer ListProjects(Arguments args)
    {
        var projects = library.FindProjects().Select(Project.Open).Select(p => (Project: p, Moves: p.ReadMoves())).ToList();
        if (args.Has("json"))
            return new Answer { Data = projects.Select(p => new { p.Project.Description.Name, p.Project.Folder, moves = p.Moves.Count, open = p.Moves.Sum(CountOpen) }) };
        var say = new Answer();
        if (projects.Count == 0) say.Line($"No projects in {library.ProjectsFolder}. The user makes them in the window.");
        foreach (var (project, moves) in projects)
            say.Line($"{project.Description.Name}, {Count(moves.Count, "move")}, {CommentCount(moves.Sum(CountOpen))}, {project.Folder}");
        return say;
    }

    public Answer ListMoves(Arguments args)
    {
        var project = NeedProject(args);
        var moves = project.ReadMoves();
        if (args.Has("json"))
            return new Answer { Data = moves.Select(m => new { m.Description.Name, m.Description.Goal, m.Folder, version = m.LatestVersion, empty = m.IsEmpty, open = CountOpen(m) }) };
        var say = new Answer();
        say.Line($"{project.Description.Name}: {Count(moves.Count, "move")}");
        WriteGoals(say, project, null);
        foreach (var move in moves)
        {
            say.Line($"{move.Description.Name}, {CommentCount(CountOpen(move))}" + (move.IsEmpty ? ", empty pose so far" : $", version {move.LatestVersion}") + $", {speech.NameFor(move)}");
            if (move.Description.Goal.Length > 0) say.Indented(move.Description.Goal);
            if (move.ReadLayering() is { IsUsual: false } layering) say.Indented($"Layers: {layering.InWords}{(layering.ByAi ? "" : ", set by the user")}");
        }
        return say;
    }

    public Answer SetLayer(Arguments args)
    {
        var move = NeedMove(NeedProject(args), args);
        var body = move.BodyWith(library, PlacedObjects.None);
        var over = args.Text("over") is { } wanted ? Path.GetFileName(Arguments.Pick(move.MovesBelow(library), m => Path.GetFileName(m.Folder), wanted, "move").Folder) : null;
        var changed = move.ChangeLayering(library, _ => new Layering(
            Layering.Chosen(body, args.List("parts") ?? [], args.List("without") ?? []), args.Whole("layer", Layering.Usual, Layering.Lowest, Layering.Highest), over), true);
        var say = new Answer();
        say.Line($"{move.Description.Name}: {changed.InWords}. The user can change it.");
        return say;
    }

    public Answer AddMove(Arguments args)
    {
        var project = NeedProject(args);
        if (args.Words.Count == 0) throw new Mistake("What is the move called? Write: questi new \"Kick\"");
        library.NeedBodies();
        var last = project.ReadMoves().OrderBy(m => Directory.GetCreationTimeUtc(m.Folder)).LastOrDefault()?.Description;
        var body = args.Text("body") is null && last is not null && library.Bodies.FirstOrDefault(b => b.Name == last.Body) is { } same ? same
            : args.Text("body") is { } name ? Arguments.Pick(library.Bodies, b => b.Name, name, "body") : library.NeedBodies();
        var move = project.AddMove(library, new MoveDescription(
            string.Join(' ', args.Words).Trim(), args.Text("goal")?.Trim() ?? "", null, body.Name, args.Number("length", 1), !args.Has("length")));
        var say = new Answer();
        say.Line($"{move.Description.Name} was added, {(args.Has("length") ? $"{move.Description.Length:0.000} s" : "length still open")}, {body.Name}. It shows an empty pose.");
        if (move.ReadObjects() is { Objects.Count: > 0 } placed) say.Line($"It starts with {placed.InWords}.");
        say.Line(move.Folder);
        return say;
    }

    public Answer ShowComments(Arguments args)
    {
        var project = NeedProject(args);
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
            return new Answer
            {
                Data = new
                {
                    project = project.Folder,
                    project.Description.Goal,
                    moves = all.Select(m => new
                    {
                        m.Move.Description.Name, m.Move.Description.Goal, m.Move.Folder,
                        comments = m.Shown.Select(c => new
                        {
                            c.Id, c.Version, c.Round, state = c.State.ToString().ToLowerInvariant(), c.Target.Part, c.Target.Parts, c.Target.From, c.Target.To, c.Text,
                            drawn = c.Drawing?.Words, picture = c.Drawing is null ? null : m.Move.PictureOf(c, m.Move.Play(library, c.Version)),
                            copy = c.Likeness is null ? null : m.Move.LikenessInWords(c, m.Move.Play(library, c.Version)),
                            comparison = c.Likeness is null ? null : m.Move.ComparisonOf(c, m.Move.Play(library, c.Version)),
                            replies = c.Replies.Select(r => new { r.By, r.Text }),
                        }),
                        good = m.Notes.Good.Select(g => new { g.Id, g.Version, g.Target.Part, g.Target.Parts, g.Target.From, g.Target.To, g.Text }),
                    }),
                },
            };
        }
        var say = new Answer();
        var (others, drafts) = (all.Sum(m => m.Others), all.Sum(m => m.Notes.Drafts));
        say.Line($"{project.Description.Name}: {all.Sum(m => m.Shown.Count)} {(args.Has("all") ? "in total" : "open")}"
            + (others > 0 ? $", {others} answered or closed ({args.Say("all")} shows them)" : "") + (drafts > 0 ? $". The user is writing {drafts} more" : ""));
        WriteGoals(say, project, null);
        foreach (var (move, notes, shown, _) in all.Where(m => m.Shown.Count > 0))
        {
            say.Line();
            say.Line($"== {move.Description.Name}, version {move.LatestVersion}{(move.IsEmpty ? ", empty pose so far" : "")} ==");
            if (move.Description.Goal.Length > 0) say.Line($"Goal of the move: {move.Description.Goal}");
            foreach (var wish in move.WishesInWords()) say.Line(wish);
            if (move.ReadObjects() is { Objects.Count: > 0 } placed) say.Line($"Objects: {placed.InWords}. The user placed them, they follow their limb unless \"objects\" says otherwise.");
            foreach (var comment in shown) WriteComment(say, move, comment, move.Play(library, comment.Version));
            if (notes.Good.Count > 0)
            {
                say.Line("Good, do not change:");
                foreach (var good in notes.Good) say.Indented(good.Target.InWords + (good.Text.Length > 0 ? $". {good.Text}" : ""));
            }
            if (move.LatestVersion > shown.Min(c => c.Version)) say.Line("Some comments are about an older version. Check whether they still apply.");
            foreach (var line in speech.WhatToDoWith(library, move, shown[0])) say.Line(line);
        }
        return say;
    }

    private void WriteComment(Answer say, Move move, Comment comment, Take take)
    {
        say.Line($"Comment {comment.Id}, {comment.State.ToString().ToLowerInvariant()}, version {comment.Version}: {comment.Target.InWords}{(comment.Target is { Limb: not null, Parts: { } parts } ? $". The parts are {string.Join(", ", parts)}" : "")}");
        if (comment.Text.Length > 0) say.Indented(comment.Text);
        if (comment.Drawing is { } drawing)
        {
            foreach (var line in drawing.Words) say.Indented($"Drawn: {line}");
            say.Indented(speech.PointToPicture(say, "Picture, if the words are not enough", move, comment, move.PictureOf(comment, take)));
        }
        if (comment.Likeness is not null)
        {
            foreach (var line in move.LikenessInWords(comment, take)) say.Indented(line);
            say.Indented(speech.PointToPicture(say, "Reference and ours in one picture", move, comment, move.ComparisonOf(comment, take)));
        }
        foreach (var reply in comment.Replies) say.Indented($"{(reply.By == Questi.Core.Reply.Ai ? "AI" : "User")}: {reply.Text}");
    }

    public Answer Reply(Arguments args)
    {
        if (args.Words.Count == 0 || !int.TryParse(args.Words[0], out var id)) throw new Mistake("Which comment? Write: questi reply 3 \"what you changed\"");
        if (args.Has("file") == args.Words.Count > 1 || args.Words.Count > 2)
            throw new Mistake("Give the answer once: in quotation marks after the number, or with --file.");
        var text = args.Text("file") is { } file ? File.ReadAllText(file) : args.Words[1];
        var move = NeedMove(NeedProject(args), args);
        move.ChangeNotes(n => n.AnswerByAi(id, text));
        var say = new Answer();
        say.Line($"Comment {id} of {move.Description.Name} is answered. The user decides whether to close it.");
        return say;
    }
}
