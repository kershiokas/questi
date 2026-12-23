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
        return say;
    }

    public Answer ReadAnimation(Arguments args)
    {
        var move = NeedMove(NeedProject(args), args);
        if (args.Has("draft")) NeedDraft(move);
        var animation = args.Has("draft") ? move.ReadDraft() : move.ReadAsAnimation(library, args.Has("version") ? args.Whole("version", 1, 1, int.MaxValue) : null);
        if (args.Has("length")) animation = animation.WithLength(args.Number("length", 1));
        animation = animation with { By = null, Changes = null, Saved = null };
        var say = new Answer();
        say.Line($"{move.Description.Name}, {Which(args, move)}: {Describe(animation)}.");
        WarnAboutManyPoses(say, animation);
        if (move.Description.LengthInWords is { } length) say.Line(length);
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

    private static string Describe(Animation animation) => $"{Count(animation.Poses.Count, "pose")}, {animation.Length:0.000} s";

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
            return new Answer { Data = moves.Select(m => new { m.Description.Name, m.Description.Goal, m.Folder, version = m.LatestVersion, empty = IsEmpty(m), open = CountOpen(m) }) };
        var say = new Answer();
        say.Line($"{project.Description.Name}: {Count(moves.Count, "move")}");
        WriteGoals(say, project, null);
        foreach (var move in moves)
        {
            say.Line($"{move.Description.Name}, {CommentCount(CountOpen(move))}" + (IsEmpty(move) ? ", empty pose so far" : $", version {move.LatestVersion}") + $", {speech.NameFor(move)}");
            if (move.Description.Goal.Length > 0) say.Indented(move.Description.Goal);
        }
        return say;
    }

    public Answer AddMove(Arguments args)
    {
        var project = NeedProject(args);
        if (args.Words.Count == 0) throw new Mistake("What is the move called? Write: questi new \"Kick\"");
        var last = project.ReadMoves().OrderBy(m => Directory.GetCreationTimeUtc(m.Folder)).LastOrDefault()?.Description;
        var body = args.Text("body") is null && last is not null && library.Bodies.FirstOrDefault(b => b.Name == last.Body) is { } same ? same
            : args.Text("body") is { } name ? Arguments.Pick(library.Bodies, b => b.Name, name, "body") : library.Bodies[0];
        var ways = library.WaysToHold(body);
        var held = args.Text("holding") is { } thing ? Arguments.Pick(ways, w => w.Name, thing, "object").Name
            : ways.Any(w => w.Name == last?.Holding) ? last!.Holding : ways[0].Name;
        var move = project.AddMove(new MoveDescription(
            string.Join(' ', args.Words).Trim(), args.Text("goal")?.Trim() ?? "", null, null, body.Name, held, args.Number("length", 1), !args.Has("length")));
        var say = new Answer();
        say.Line($"{move.Description.Name} was added, {(args.Has("length") ? $"{move.Description.Length:0.000} s" : "length still open")}, {body.Name}, holding {held.ToLowerInvariant()}. It shows an empty pose.");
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
                            c.Id, c.Version, c.Round, state = c.State.ToString().ToLowerInvariant(), c.Target.Part, c.Target.From, c.Target.To, c.Text,
                            drawn = c.Drawing?.Words, picture = c.Drawing is null ? null : m.Move.PictureOf(c, m.Move.Play(library, c.Version)),
                            copy = c.Likeness is null ? null : m.Move.LikenessInWords(c, m.Move.Play(library, c.Version)),
                            comparison = c.Likeness is null ? null : m.Move.ComparisonOf(c, m.Move.Play(library, c.Version)),
                            replies = c.Replies.Select(r => new { r.By, r.Text }),
                        }),
                        good = m.Notes.Good.Select(g => new { g.Id, g.Version, g.Target.Part, g.Target.From, g.Target.To, g.Text }),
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
            say.Line($"== {move.Description.Name}, version {move.LatestVersion}{(IsEmpty(move) ? ", empty pose so far" : "")} ==");
            if (move.Description.Goal.Length > 0) say.Line($"Goal of the move: {move.Description.Goal}");
            if (move.Description.LengthInWords is { } length) say.Line(length);
            if (move.ReadObjects(library) is { Objects.Count: > 0 } placed) say.Line($"Objects: {placed.InWords}. The user placed them, they follow their limb.");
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
        say.Line($"Comment {comment.Id}, {comment.State.ToString().ToLowerInvariant()}, version {comment.Version}: {comment.Target.InWords}");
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
