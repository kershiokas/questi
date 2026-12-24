using System.Globalization;
using System.Text.Json.Serialization;

namespace Questi.Core;

public enum CommentState
{
    Draft,
    Open,
    Answered,
    Closed,
}

public sealed record Reply(string By, string Text, DateTime At)
{
    public const string User = "user";
    public const string Ai = "ai";
}

public sealed record Target(string? Part, double? From, double? To)
{
    public static Target Everything { get; } = new(null, null, null);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Parts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Limb { get; init; }

    [JsonIgnore]
    public IReadOnlyList<string> AllParts => Parts ?? (Part is null ? [] : [Part]);

    [JsonIgnore]
    public string? Named => Parts is null ? Part : Limb ?? NameOf(Parts);

    public static string NameOf(IReadOnlyList<string> parts) => parts.Count == 1 ? parts[0] : $"{parts[0]} to {parts[^1]}";

    [JsonIgnore]
    public bool IsFrame => From is { } from && To is { } to && to - from < 1e-6;

    [JsonIgnore]
    public string InWords
    {
        get
        {
            var time = From is not { } from || To is not { } to ? "whole move"
                : IsFrame ? string.Create(CultureInfo.InvariantCulture, $"at {from:0.000} s")
                : string.Create(CultureInfo.InvariantCulture, $"{from:0.000} to {to:0.000} s");
            return Named is null ? time : $"{Named}, {time}";
        }
    }
}

public sealed record Comment(int Id, int Version, Target Target, string Text, CommentState State, IReadOnlyList<Reply> Replies, DateTime At,
    Drawing? Drawing = null, Likeness? Likeness = null, int Round = 0);

public sealed record GoodPart(int Id, int Version, Target Target, string Text, DateTime At);

public sealed record Notes(int NextId, IReadOnlyList<Comment> Comments, IReadOnlyList<GoodPart> Good)
{
    public static Notes Empty { get; } = new(1, [], []);

    public Notes Add(Target target, string text, int version, Drawing? drawing = null, Likeness? likeness = null) => this with
    {
        NextId = NextId + 1,
        Comments = [.. Comments, new Comment(
            NextId, version, target, drawing is null && likeness is null ? Written(text) : text.Trim(), CommentState.Draft, [], DateTime.UtcNow, drawing, likeness)],
    };

    public Notes MarkGood(Target target, string text, int version) => this with
    {
        NextId = NextId + 1,
        Good = [.. Good, new GoodPart(NextId, version, target, text.Trim(), DateTime.UtcNow)],
    };

    public Notes Unmark(int id) => this with { Good = Good.Where(g => g.Id != id).ToList() };

    public Notes AnswerByAi(int id, string text)
    {
        var state = Find(id).State;
        if (state == CommentState.Closed) throw new ProjectProblem($"Comment {id} was closed by the user, so it needs no answer.");
        if (state == CommentState.Draft) throw new ProjectProblem($"The user is still writing comment {id} and has not sent it.");
        return Change(id, c => c with { State = CommentState.Answered, Replies = [.. c.Replies, new Reply(Reply.Ai, Written(text), DateTime.UtcNow)] });
    }

    public Notes AnswerByUser(int id, string text) =>
        Change(id, c => c with { State = CommentState.Draft, Replies = [.. c.Replies, new Reply(Reply.User, Written(text), DateTime.UtcNow)] });

    [JsonIgnore]
    public int Drafts => Comments.Count(c => c.State == CommentState.Draft);

    public Notes Send(int round)
    {
        if (Drafts == 0) throw new ProjectProblem("There is nothing new to send.");
        return this with
        {
            Comments = Comments.Select(c => c.State == CommentState.Draft ? c with { State = CommentState.Open, Round = round } : c).ToList(),
        };
    }

    public Notes EditDraft(int id, string text) => Change(id, c => NeedDraft(c).Replies.Count == 0
        ? c with { Text = c.Drawing is null && c.Likeness is null ? Written(text) : text.Trim() }
        : c with { Replies = [.. c.Replies.SkipLast(1), c.Replies[^1] with { Text = Written(text) }] });

    public Notes DeleteDraft(int id)
    {
        var draft = NeedDraft(Find(id));
        if (draft.Replies.Count == 0) return this with { Comments = Comments.Where(c => c.Id != id).ToList() };
        var left = draft.Replies.SkipLast(1).ToList();
        return Change(id, c => c with
        {
            Replies = left,
            State = left.Count > 0 && left[^1].By == Reply.Ai ? CommentState.Answered : CommentState.Open,
        });
    }

    private static Comment NeedDraft(Comment comment) => comment.State == CommentState.Draft ? comment
        : throw new ProjectProblem($"Comment {comment.Id} was already sent, so it cannot be changed. Answer it or close it.");

    public Notes SetClosed(int id, bool closed) => Change(id, c => c with
    {
        State = closed ? CommentState.Closed
            : c.Replies.Count > 0 && c.Replies[^1].By == Reply.Ai ? CommentState.Answered
            : CommentState.Open,
    });

    public Comment Find(int id) => Comments.FirstOrDefault(c => c.Id == id)
        ?? throw new ProjectProblem(Comments.Count == 0
            ? "There are no comments yet."
            : $"There is no comment {id}. There are: {string.Join(", ", Comments.Select(c => c.Id))}.");

    private Notes Change(int id, Func<Comment, Comment> change)
    {
        Find(id);
        return this with { Comments = Comments.Select(c => c.Id == id ? change(c) : c).ToList() };
    }

    private static string Written(string text) =>
        text.Trim() is { Length: > 0 } written ? written : throw new ProjectProblem("The text is empty.");
}
