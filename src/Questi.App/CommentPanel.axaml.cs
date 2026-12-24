using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Questi.Core;

namespace Questi.App;

public partial class CommentPanel : UserControl
{
    private enum Moment
    {
        Whole,
        Frame,
        Stretch,
    }

    private readonly record struct Look(string Text, IBrush Color);

    private Notes _notes = Notes.Empty;
    private Moment _moment = Moment.Whole;
    private PartChoice _parts = PartChoice.None;
    private Anatomy? _anatomy;
    private double _time;
    private (double From, double To)? _mark;
    private int? _answering;
    private bool _editing;
    private int? _chosen;
    private bool _showClosed;
    private readonly HashSet<CopyWhat> _copying = [CopyWhat.Pose];
    private string? _reference;
    private (double Time, int Angles)? _drawing;

    public CommentPanel()
    {
        InitializeComponent();
        ClearPart.Click += (_, _) => PartChanged?.Invoke(PartChoice.None);
        WholeLimb.Click += (_, _) => PartChanged?.Invoke(_parts with { WholeLimbs = !_parts.WholeLimbs });
        WholeMove.Click += (_, _) => Choose(Moment.Whole);
        ThisFrame.Click += (_, _) => Choose(Moment.Frame);
        ThisStretch.Click += (_, _) => Choose(Moment.Stretch);
        Send.Click += (_, _) => SendWords();
        SendAll.Click += (_, _) => Sent?.Invoke();
        Words.TextChanged += (_, _) => PendingChanged?.Invoke();
        MarkGood.Click += (_, _) => Finish(MarkedGood?.Invoke(CurrentTarget, Words.Text ?? ""));
        Cancel.Click += (_, _) =>
        {
            Words.Text = "";
            StopAnswering();
        };
        ShowClosed.Click += (_, _) =>
        {
            _showClosed = !_showClosed;
            Refresh();
        };
        AddReference.Click += (_, _) => ReferenceWanted?.Invoke();
        DropReference.Click += (_, _) => ReferenceDropped?.Invoke();
        foreach (var (button, what) in CopyButtons)
            button.Click += (_, _) =>
            {
                if (!_copying.Remove(what)) _copying.Add(what);
                ShowCopying();
            };
        Words.AddHandler(KeyDownEvent, OnWordsKey, RoutingStrategies.Tunnel);
        ShowTarget();
    }

    public event Func<Target, string, string?>? Added;
    public event Func<Target, string, string?>? MarkedGood;
    public event Func<int, string, string?>? Answered;
    public event Func<int, string, string?>? Edited;
    public event Action<int>? Deleted;
    public event Action? Sent;
    public event Action? PendingChanged;
    public event Action<int, bool>? ClosedChanged;
    public event Action<int>? Unmarked;
    public event Action<int>? Clicked;
    public event Action<PartChoice>? PartChanged;
    public event Action? ReferenceWanted;
    public event Action? ReferenceDropped;
    public event Action<int>? BothWanted;

    public Func<Comment, IReadOnlyList<string>>? Describe { get; set; }

    public IReadOnlyList<CopyWhat> Copying => _copying.Order().ToList();

    private (Button Button, CopyWhat What)[] CopyButtons => [(CopyPose, CopyWhat.Pose), (CopyTiming, CopyWhat.Timing), (CopyFeel, CopyWhat.Feel)];

    public int Version { get; set; } = 1;

    public bool HasWords => !string.IsNullOrWhiteSpace(Words.Text);

    private Target CurrentTarget => _anatomy is null ? MomentTarget : _parts.On(MomentTarget, _anatomy);

    private Target MomentTarget => _drawing is { } drawing ? new Target(null, drawing.Time, drawing.Time) : _moment switch
    {
        Moment.Frame => new Target(null, _time, _time),
        Moment.Stretch when _mark is { } mark => new Target(null, mark.From, mark.To),
        _ => new Target(null, null, null),
    };

    public void Start()
    {
        Words.Text = "";
        (_parts, _anatomy) = (PartChoice.None, null);
        (_mark, _moment, _showClosed) = (null, Moment.Whole, false);
        StopAnswering();
        Complain(null);
    }

    public void SetParts(PartChoice parts, Anatomy anatomy)
    {
        (_parts, _anatomy) = (parts, anatomy);
        ShowTarget();
    }

    public void SetTime(double time)
    {
        _time = time;
        if (_moment == Moment.Frame) ShowTarget();
    }

    public void SetMark((double From, double To)? mark)
    {
        _mark = mark;
        _moment = mark is not null ? Moment.Stretch : _moment == Moment.Stretch ? Moment.Whole : _moment;
        ShowTarget();
    }

    public void SetDrawing((double Time, int Angles)? drawing)
    {
        _drawing = drawing;
        ShowTarget();
    }

    public void SetReference(string? reference)
    {
        _reference = reference;
        _copying.Clear();
        _copying.Add(CopyWhat.Pose);
        LikeName.Text = reference;
        ShowCopying();
        ShowTarget();
    }

    private void ShowCopying()
    {
        foreach (var (button, what) in CopyButtons) button.Classes.Set("chosen", _copying.Contains(what));
    }

    public AiBar Ai => AiChoices;

    public bool AddsOne => !_editing && (HasWords || _answering is null && (_reference is not null || _drawing is not null));

    public bool AddPending()
    {
        if (!HasWords && !AddsOne) return true;
        SendWords();
        return !Problem.IsVisible;
    }

    public void ShowSending(string text, bool possible)
    {
        SendAll.Content = text;
        SendAll.IsEnabled = possible;
    }

    public void Complain(string? problem)
    {
        Problem.Text = problem;
        Problem.IsVisible = problem is not null;
        PlaceAgain();
    }

    public void Show(Notes notes, int? chosen)
    {
        (_notes, _chosen) = (notes, chosen);
        if (_answering is { } id && notes.Comments.All(c => c.Id != id)) StopAnswering();
        Refresh();
    }

    private void Choose(Moment moment)
    {
        if (moment == Moment.Stretch && _mark is null) Complain("Mark a stretch under the playback bar first.");
        else
        {
            Complain(null);
            _moment = moment;
        }
        ShowTarget();
    }

    private void PlaceAgain() => Dispatcher.UIThread.Post(() =>
    {
        Form.InvalidateArrange();
        Whole.InvalidateArrange();
    }, DispatcherPriority.Background);

    private void ShowTarget()
    {
        PlaceAgain();
        PartName.Text = CurrentTarget.Named ?? (_drawing is null ? "Whole body" : "Body part you draw on");
        Moments.IsVisible = _drawing is null;
        MarkGood.IsVisible = _drawing is null && _reference is null && _answering is null;
        LikeForm.IsVisible = _reference is not null && _answering is null;
        AddReference.IsVisible = _reference is null && _answering is null;
        PartButtons.IsVisible = _parts.Clicked.Count > 0;
        WholeLimb.IsVisible = _anatomy is not null && _parts.HasMore(_anatomy);
        WholeLimb.Content = _parts.Clicked.Count > 1 ? "WHOLE LIMBS" : "WHOLE LIMB";
        WholeLimb.Classes.Set("chosen", _parts.WholeLimbs);
        PendingChanged?.Invoke();
        WholeMove.Classes.Set("chosen", _moment == Moment.Whole);
        ThisFrame.Classes.Set("chosen", _moment == Moment.Frame);
        ThisStretch.Classes.Set("chosen", _moment == Moment.Stretch);
        var target = CurrentTarget with { Part = null, Parts = null, Limb = null };
        if (_drawing is { } drawing)
        {
            When.Text = $"Your drawing {target.InWords}, {drawing.Angles} {(drawing.Angles == 1 ? "angle" : "angles")}.";
            return;
        }
        When.Text = target.From is null ? "From start to end" : char.ToUpper(target.InWords[0], CultureInfo.InvariantCulture) + target.InWords[1..];
    }

    private void SendWords() => Finish(_answering is { } id
        ? (_editing ? Edited : Answered)?.Invoke(id, Words.Text ?? "")
        : Added?.Invoke(CurrentTarget, Words.Text ?? ""));

    private void Finish(string? problem)
    {
        Complain(problem);
        if (problem is not null) return;
        Words.Text = "";
        StopAnswering();
    }

    private void Answer(int id) => WriteAbout(id, false, $"ANSWER TO COMMENT {id}", "ADD ANSWER", "");

    private void Edit(Comment draft) => WriteAbout(draft.Id, true, $"CHANGE COMMENT {draft.Id}", "SAVE",
        draft.Replies.Count > 0 ? draft.Replies[^1].Text : draft.Text);

    private void WriteAbout(int id, bool editing, string title, string button, string text)
    {
        (_answering, _editing) = (id, editing);
        FormTitle.Text = title;
        Send.Content = button;
        Words.Text = text;
        TargetForm.IsVisible = MarkGood.IsVisible = LikeForm.IsVisible = AddReference.IsVisible = false;
        Cancel.IsVisible = true;
        Complain(null);
        PlaceAgain();
        Words.Focus();
        Words.CaretIndex = text.Length;
    }

    private void StopAnswering()
    {
        (_answering, _editing) = (null, false);
        FormTitle.Text = "NEW COMMENT";
        Send.Content = "ADD COMMENT";
        TargetForm.IsVisible = true;
        Cancel.IsVisible = false;
        ShowTarget();
    }

    private void OnWordsKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        SendWords();
        e.Handled = true;
    }

    private void Refresh()
    {
        var closed = _notes.Comments.Count(c => c.State == CommentState.Closed);
        ShowClosed.IsVisible = closed > 0;
        ShowClosed.Content = _showClosed ? "HIDE CLOSED" : $"SHOW {closed} CLOSED";
        var shown = _notes.Comments.Where(c => _showClosed || c.State != CommentState.Closed).Reverse()
            .OrderBy(c => c.State != CommentState.Draft).ToList();
        NoComments.IsVisible = _notes.Comments.Count == 0;
        Cards.Children.Clear();
        foreach (var comment in shown) Cards.Children.Add(CommentCard(comment));
        GoodSection.IsVisible = _notes.Good.Count > 0;
        GoodCards.Children.Clear();
        foreach (var good in _notes.Good) GoodCards.Children.Add(GoodCard(good));
    }

    private Border CommentCard(Comment comment)
    {
        var inside = new StackPanel { Spacing = 6 };
        var state = comment.State switch
        {
            CommentState.Draft => new Look("NOT SENT", NotSent),
            CommentState.Open => new Look("SENT", Brushes.White),
            CommentState.Answered => new Look("ANSWERED", Brushes.White),
            _ => new Look("CLOSED", Quiet),
        };
        var top = new DockPanel();
        var stateText = new TextBlock { Text = state.Text, Foreground = state.Color, FontSize = 12 };
        DockPanel.SetDock(stateText, Dock.Right);
        top.Children.Add(stateText);
        top.Children.Add(Line($"{comment.Id}   {comment.Target.InWords}" + (comment.Version < Version ? $", version {comment.Version}" : ""), Quiet, 12));
        inside.Children.Add(top);
        if (comment.Text.Length > 0) inside.Children.Add(Line(comment.Text, Brushes.White, 14));
        if (comment.Drawing is { } drawing)
        {
            inside.Children.Add(Line("Drawing", Quiet, 12));
            inside.Children.Add(Line(string.Join("\n", drawing.Words), Brushes.White, 13));
        }
        if (comment.Likeness is not null)
        {
            inside.Children.Add(Line(string.Join("\n", Describe?.Invoke(comment) ?? []), Brushes.White, 13));
            var both = Small("SEE BOTH", () => BothWanted?.Invoke(comment.Id));
            both.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            inside.Children.Add(both);
        }
        foreach (var reply in comment.Replies)
        {
            inside.Children.Add(Line(reply.By == Reply.Ai ? "AI" : "You", Quiet, 12));
            inside.Children.Add(Line(reply.Text, Brushes.White, 14));
        }
        var isClosed = comment.State == CommentState.Closed;
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4 };
        if (comment.State == CommentState.Draft)
        {
            buttons.Children.Add(Small("CHANGE", () => Edit(comment)));
            buttons.Children.Add(Small("DELETE", () => Deleted?.Invoke(comment.Id)));
        }
        else
        {
            buttons.Children.Add(Small(isClosed ? "OPEN AGAIN" : "CLOSE", () => ClosedChanged?.Invoke(comment.Id, !isClosed)));
            if (!isClosed) buttons.Children.Add(Small("ANSWER", () => Answer(comment.Id)));
        }
        inside.Children.Add(buttons);
        return Card(comment.Id, inside);
    }

    private Border GoodCard(GoodPart good)
    {
        var inside = new StackPanel { Spacing = 6 };
        inside.Children.Add(Line(good.Target.InWords, Quiet, 12));
        if (good.Text.Length > 0) inside.Children.Add(Line(good.Text, Brushes.White, 14));
        var remove = Small("CAN CHANGE AGAIN", () => Unmarked?.Invoke(good.Id));
        remove.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        inside.Children.Add(remove);
        return Card(good.Id, inside);
    }

    private Border Card(int id, Control inside)
    {
        var card = new Border { Child = inside, Cursor = new Cursor(StandardCursorType.Hand) };
        card.Classes.Add("card");
        card.Classes.Set("chosen", id == _chosen);
        card.PointerPressed += (_, e) =>
        {
            Clicked?.Invoke(id);
            e.Handled = true;
        };
        if (id == _chosen) card.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(card.BringIntoView);
        return card;
    }

    private static Button Small(string text, Action act)
    {
        var button = new Button { Content = text };
        button.Classes.Add("small");
        button.Click += (_, _) => act();
        return button;
    }

    private static TextBlock Line(string text, IBrush color, double size) =>
        new() { Text = text, Foreground = color, FontSize = size, TextWrapping = TextWrapping.Wrap };

    private static readonly IBrush NotSent = new SolidColorBrush(Color.Parse("#FF8A8C"));
    private static readonly IBrush Quiet = new SolidColorBrush(Color.Parse("#A4ABB7"));
}
