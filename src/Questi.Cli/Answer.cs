using System.Text;
using Questi.Core;

namespace Questi.Cli;

public sealed record Attachment(string Caption, string Path);

public sealed class Answer
{
    private readonly StringBuilder _text = new();
    private readonly List<Attachment> _attachments = [];

    public string Text => _text.ToString();

    public string? File { get; init; }

    public Picture? Picture { get; init; }

    public object? Data { get; init; }

    public IReadOnlyList<Attachment> Attachments => _attachments;

    public void Line(string line = "") => _text.AppendLine(line);

    public void Indented(string text)
    {
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n')) Line($"  {line}");
    }

    public void Attach(string caption, string path) => _attachments.Add(new Attachment(caption, path));
}
