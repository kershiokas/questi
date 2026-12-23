using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Questi.Core;

namespace Questi.App;

public sealed record Segment(int Id, double From, double To, string Label, bool Good);

public sealed class Timeline : Control
{
    private const double Side = 14;
    private const double BarTop = 26;
    private const double BarHeight = 34;
    private const double MarkTop = BarTop + BarHeight + 4;
    private const double MarkHeight = 20;
    private const double RowsTop = MarkTop + MarkHeight + 4;
    private const double RowHeight = 18;
    private const int MostRows = 3;
    private const double Frame = 1 / Take.FrameRate;

    private static readonly IBrush BarBrush = Brush("#272B33");
    private static readonly IBrush HitBrush = Brush("#7A2A2E");
    private static readonly IBrush MarkGround = Brush("#20242B");
    private static readonly IBrush MarkBrush = Brush("#ECEEF1");
    private static readonly IBrush CommentBrush = Brush("#4C5566");
    private static readonly IBrush GoodBrush = Brush("#2F3B38");
    private static readonly IBrush Accent = Brush("#E5383B");
    private static readonly IBrush Quiet = Brush("#969DAA");
    private static readonly IPen Tick = new Pen(Brush("#454B58"));
    private static readonly IPen Chosen = new Pen(Brush("#E5383B"), 2);
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI");

    private enum Drag
    {
        None,
        Time,
        Mark,
    }

    private Drag _drag;
    private double _markFrom;
    private IReadOnlyList<(Segment Segment, int Row)> _segments = [];
    private int? _chosen;
    private bool _commenting;
    private double _length = 1;
    private IReadOnlyList<Core.Stretch> _stretches = [];
    private double _time;

    public (double From, double To)? Mark { get; private set; }

    public event Action<double>? Scrubbed;
    public event Action? Marked;
    public event Action<int>? SegmentClicked;

    public Timeline()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        Resize();
    }

    public void SetTake(Take take)
    {
        (_length, _stretches, Mark) = (take.Length, take.Stretches, null);
        InvalidateVisual();
    }

    public void SetTime(double time)
    {
        _time = time;
        InvalidateVisual();
    }

    public void SetCommenting(bool commenting)
    {
        _commenting = commenting;
        Mark = null;
        Resize();
    }

    public void SetMark((double From, double To)? mark)
    {
        Mark = mark;
        InvalidateVisual();
    }

    public void SetSegments(IReadOnlyList<Segment> segments, int? chosen)
    {
        var rows = new List<double>();
        _segments = segments.OrderBy(s => s.From).Select(segment =>
        {
            var row = rows.FindIndex(end => end < segment.From - 1e-6);
            var end = Math.Max(segment.To, segment.From + _length * 0.07);
            if (row < 0)
            {
                row = rows.Count;
                rows.Add(end);
            }
            else rows[row] = end;
            return (segment, Math.Min(row, MostRows - 1));
        }).ToList();
        _chosen = chosen;
        Resize();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.FillRectangle(BarBrush, new Rect(Side, BarTop, BarWidth, BarHeight));
        foreach (var stretch in _stretches)
        {
            context.FillRectangle(HitBrush, new Rect(X(stretch.From), BarTop, X(stretch.To) - X(stretch.From), BarHeight));
            Write(context, stretch.Name.ToUpperInvariant(), X(stretch.From) + 8, BarTop + 9, Brushes.White);
        }
        for (var frame = 0; frame * Frame <= _length && BarWidth * Frame / _length >= 4; frame++)
            context.DrawLine(Tick, new Point(X(frame * Frame), BarTop + BarHeight - 7), new Point(X(frame * Frame), BarTop + BarHeight));
        var step = new[] { 0.1, 0.2, 0.5, 1, 2, 5 }.FirstOrDefault(s => _length / s <= 14, 10);
        for (var i = 0; i * step <= _length + 1e-6; i++)
        {
            var x = X(i * step);
            context.DrawLine(Tick, new Point(x, BarTop - 6), new Point(x, BarTop));
            Write(context, (i * step).ToString("0.0", CultureInfo.InvariantCulture) + " s", Math.Min(x, Bounds.Width - 34), 2, Quiet);
        }
        if (_commenting) RenderComments(context);

        var head = X(_time);
        context.FillRectangle(Accent, new Rect(head - 5, BarTop - 10, 10, 6));
        context.FillRectangle(Brushes.White, new Rect(head - 1, BarTop - 4, 2, BarHeight + 8));
    }

    private void RenderComments(DrawingContext context)
    {
        context.FillRectangle(MarkGround, new Rect(Side, MarkTop, BarWidth, MarkHeight));
        if (Mark is { } mark)
        {
            context.FillRectangle(MarkBrush, new Rect(X(mark.From), MarkTop, X(mark.To) - X(mark.From), MarkHeight));
            Write(context, string.Create(CultureInfo.InvariantCulture, $"{mark.From:0.000} to {mark.To:0.000} s"), X(mark.From) + 6, MarkTop + 3, Brushes.Black);
        }
        else Write(context, "Drag here to mark a stretch", Side + 8, MarkTop + 3, Quiet);
        foreach (var (segment, row) in _segments)
        {
            var place = PlaceOf(segment, row);
            context.DrawRectangle(segment.Good ? GoodBrush : CommentBrush, segment.Id == _chosen ? Chosen : null, place);
            using (context.PushClip(place)) Write(context, segment.Label, place.X + 5, place.Y + 1, Brushes.White);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (_commenting && at.Y >= RowsTop - 2)
        {
            if (_segments.LastOrDefault(s => PlaceOf(s.Segment, s.Row).Contains(at)).Segment is { } segment) SegmentClicked?.Invoke(segment.Id);
            return;
        }
        _drag = _commenting && at.Y >= MarkTop - 2 ? Drag.Mark : Drag.Time;
        _markFrom = TimeAt(at.X);
        e.Pointer.Capture(this);
        Follow(at.X);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag != Drag.None) Follow(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.Mark) Marked?.Invoke();
        _drag = Drag.None;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = Drag.None;
    }

    private void Follow(double x)
    {
        var time = TimeAt(x);
        if (_drag == Drag.Time)
        {
            Scrubbed?.Invoke(time);
            return;
        }
        SetMark(Math.Abs(time - _markFrom) < Frame / 2 ? null : (Math.Min(time, _markFrom), Math.Max(time, _markFrom)));
    }

    private Rect PlaceOf(Segment segment, int row) => new(
        X(segment.From), RowsTop + row * RowHeight, Math.Max(26, X(segment.To) - X(segment.From)), RowHeight - 2);

    private void Resize()
    {
        var rows = _segments.Count == 0 ? 0 : _segments.Max(s => s.Row) + 1;
        Height = _commenting ? RowsTop + rows * RowHeight + 2 : BarTop + BarHeight + 12;
        InvalidateVisual();
    }

    private double BarWidth => Math.Max(1, Bounds.Width - 2 * Side);

    private double X(double time) => Side + time / _length * BarWidth;

    private double TimeAt(double x) =>
        Math.Clamp(Math.Round((x - Side) / BarWidth * _length / Frame) * Frame, 0, _length);

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    private static void Write(DrawingContext context, string text, double x, double y, IBrush brush) =>
        context.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, brush), new Point(x, y));
}
