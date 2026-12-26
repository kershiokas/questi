using Questi.Core;

namespace Questi.Cli;

public sealed partial class Commands
{
    public Answer ListReferences(Arguments args)
    {
        var project = NeedProject(args);
        var book = project.ReadReferences();
        if (args.Has("json"))
        {
            return new Answer
            {
                Data = book.References.Select(r => new
                {
                    r.Id, r.Name, r.Note, kind = r.Kind.ToString().ToLowerInvariant(), length = Round(r.Length), r.From, r.To, r.Frames, wall = project.WallOf(r.Id),
                }),
            };
        }
        var say = new Answer();
        if (book.References.Count == 0) say.Line("The project has no references.");
        foreach (var reference in book.References)
        {
            say.Line($"Reference {reference.Id}, {reference.Name}" + (reference.HasTime ? $", {reference.Length:0.0} s long" : $", {Count(reference.Files.Count, "picture")}"));
            if (reference.Note.Length > 0) say.Indented(reference.Note);
            say.Indented($"Frames: {string.Join(", ", reference.Frames.Select(reference.FrameInWords))}");
            say.Indented(speech.PointToWall(reference, project.WallOf(reference.Id)));
        }
        return say;
    }

    public Answer DrawWall(Arguments args)
    {
        Reference? reference = null;
        FrameSource source;
        string path;
        if (args.Has("ref"))
        {
            if (args.Words.Count > 0) throw new Mistake("Give a file or --ref, not both.");
            var project = NeedProject(args);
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
        path = PicturePath(args.Text("out") ?? path);
        var crop = ReadCrop(args) ?? reference?.Crop ?? Crop.Whole;
        IReadOnlyList<double> times;
        if (args.List("at") is { } exact) times = ReadMoments(args, exact, source, 24);
        else
        {
            var (from, to) = ReadStretch(args, reference?.From ?? 0, reference?.To ?? source.LastMoment, source.Length, true);
            times = source.PickFrames(from, to, crop, args.Whole("frames", 12, 1, 24), args.Has("even"));
        }
        var hasTime = reference?.HasTime ?? FrameSource.KindOf(args.Words) != ReferenceKind.Pictures;
        var labels = times.Select(t => hasTime ? $"{t:0.000} s" : $"picture {t + 1:0}").ToList();
        var wall = Wall.Draw(source.Read(times), labels, crop);
        if (args.Has("json")) return new Answer { File = path, Picture = wall, Data = new { path, wall.Width, wall.Height, times = times.Select(Round) } };
        var say = new Answer { File = path, Picture = wall };
        say.Line($"{wall.Width} x {wall.Height} pixels, frames in reading order: {string.Join(", ", labels)}");
        return say;
    }

    private static Crop? ReadCrop(Arguments args)
    {
        if (args.List("crop") is not { } sides) return null;
        if (sides.Count != 4) throw new Mistake($"{args.Say("crop")} needs four numbers: x,y,width,height.");
        var numbers = sides.Select(s => Arguments.ToNumber(s, "crop")).ToList();
        var crop = new Crop(numbers[0], numbers[1], numbers[2], numbers[3]);
        return crop.IsUsable ? crop : throw new Mistake($"{args.Say("crop")} must stay inside the picture, with numbers from 0 to 1.");
    }

    public Answer Compare(Arguments args)
    {
        var project = NeedProject(args);
        var move = NeedMove(project, args);
        if (!args.Has("ref")) throw new Mistake($"Which reference? Add {args.Say("ref")} with its number. {speech.ListsReferences}");
        var take = move.Shown(library, PlayWanted(move, args));
        var reference = project.ReadReferences().Find(args.Whole("ref", 0, 1, int.MaxValue));
        var times = args.List("at") is { } exact ? ReadMoments(args, exact, project.OpenSource(reference), Comparison.MostFrames) : reference.Frames.Take(Comparison.MostFrames).ToList();
        var view = Arguments.Pick(View.All, v => v.Name, args.Text("view") ?? "right", "view");
        var (from, to) = ReadStretch(args, 0, take.Length, take.Length, true);
        var likeness = new Likeness(reference.Id, reference.Name, times, reference.Crop, [], new Angle(view.Yaw, view.Pitch, 1, 0, 0, 0));
        return DrawComparison(args, move, take, new Target(null, from, to), likeness, args.Text("out") ?? Path.Combine(move.Folder, "sheets", $"compare_{reference.Id}.png"));
    }

    private static Answer DrawComparison(Arguments args, Move move, Take take, Target target, Likeness likeness, string wanted)
    {
        var path = PicturePath(wanted);
        var (picture, words) = move.Compare(take, target, likeness);
        if (args.Has("json")) return new Answer { File = path, Picture = picture, Data = new { path, picture.Width, picture.Height, words, note = take.Body.Note } };
        var say = new Answer { File = path, Picture = picture };
        say.Line($"{picture.Width} x {picture.Height} pixels. Top: the reference. Bottom: {take.Title}.");
        foreach (var line in words) say.Line(line);
        if (take.Body.Note.Length > 0) say.Line(take.Body.Note);
        return say;
    }
}
