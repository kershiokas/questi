using Questi.Core;

namespace Questi.Cli;

public abstract class Speech
{
    public abstract string ListsReferences { get; }

    public abstract string MakesADraft { get; }

    public abstract string Answers { get; }

    public abstract string? SetsLimits { get; }

    public abstract string Merges { get; }

    public abstract string NameFor(Move move);

    public abstract string PointToPicture(Answer answer, string what, Move move, Comment comment, string path);

    public abstract string PointToWall(Reference reference, string path);

    public abstract IReadOnlyList<string> WhatToDoWith(Library library, Move move, Comment comment);
}

public sealed class CommandSpeech : Speech
{
    public override string ListsReferences => "questi refs lists them.";

    public override string MakesADraft => "Make one with: questi draft";

    public override string Answers => "questi reply";

    public override string? SetsLimits => "questi limits";

    public override string Merges => "With --merge it is finished together with the moves below it.";

    public override string NameFor(Move move) => $"--move {Path.GetFileName(move.Folder)}";

    public override string PointToPicture(Answer answer, string what, Move move, Comment comment, string path) => $"{what}: {path}";

    public override string PointToWall(Reference reference, string path) => $"In one picture: {path}";

    public override IReadOnlyList<string> WhatToDoWith(Library library, Move move, Comment comment)
    {
        var which = $"--project \"{move.Project.Folder}\" --move {Path.GetFileName(move.Folder)}";
        return
        [
            $"See one: {library.Tool} sheet {which} --comment {comment.Id}",
            $"Answer one: {library.Tool} reply {comment.Id} \"what you changed\" {which}",
        ];
    }
}

public sealed class ToolSpeech(bool onlyOneProject) : Speech
{
    private const int MostPictures = 8;

    private int _pictures;

    public override string ListsReferences => "look_at_reference without a number lists them.";

    public override string MakesADraft => "try_animation makes one.";

    public override string Answers => "reply";

    public override string? SetsLimits => onlyOneProject ? null : "set_limits";

    public override string Merges => "With merge it is finished together with the moves below it.";

    public override string NameFor(Move move) => $"move \"{Path.GetFileName(move.Folder)}\"";

    public override string PointToPicture(Answer answer, string what, Move move, Comment comment, string path)
    {
        if (_pictures == MostPictures) return $"{what}: use look with comment {comment.Id}";
        _pictures++;
        var caption = $"{move.Description.Name}, comment {comment.Id}";
        answer.Attach(caption, path);
        return $"{what}: below, called \"{caption}\"";
    }

    public override string PointToWall(Reference reference, string path) => $"See it: look_at_reference with reference {reference.Id}";

    public override IReadOnlyList<string> WhatToDoWith(Library library, Move move, Comment comment) =>
        [$"For the other tools: {(onlyOneProject ? "" : $"project \"{Path.GetFileName(move.Project.Folder)}\", ")}{NameFor(move)}"];
}
