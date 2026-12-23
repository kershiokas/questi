using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Questi.App;

public sealed class ReferenceBar : Control
{
    private const double Side = 14;
    private const double BarTop = 20;
    private const double BarHeight = 22;
    private const double MarkTop = BarTop + BarHeight + 4;
    private const double MarkHeight = 20;

    private static readonly IBrush BarBrush = new SolidColorBrush(Color.Parse("#272B33"));
    private static readonly IBrush MarkGround = new SolidColorBrush(Color.Parse("#20242B"));
    private static readonly IBrush MarkBrush = new SolidColorBrush(Color.Parse("#ECEEF1"));
    private static readonly IBrush Quiet = new SolidColorBrush(Color.Parse("#969DAA"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#E5383B"));
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI");

    private double _length = 1;
    private double _time;
    private double _from;
    private double _to = 1;
    private IReadOnlyList<double> _frames = [];
    private bool _scrubbing;
    private double? _markFrom;

    public ReferenceBar()
    {
        Height = MarkTop + MarkHeight + 4;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public event Action<double>? Scrubbed;
    public event Action<double, double>? Marked;

    public void Show(double length, double time, double from, double to, IReadOnlyList<double> frames)
    {
        (_length, _time, _from, _to, _frames) = (Math.Max(length, 1e-3), time, from, to, frames);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.FillRectangle(BarBrush, new Rect(Side, BarTop, BarWidth, BarHeight));
        var step = new[] { 0.1, 0.2, 0.5, 1, 2, 5, 10, 30, 60, 300, 600 }.FirstOrDefault(s => _length / s <= 14, 1800);
        for (var i = 0; i * step <= _length; i++) Write(context, (i * step).ToString("0.##", CultureInfo.InvariantCulture) + " s", X(i * step), 2, Quiet);
        foreach (var frame in _frames) context.FillRectangle(MarkBrush, new Rect(X(frame) - 1, BarTop + 5, 2, BarHeight - 10));
        context.FillRectangle(MarkGround, new Rect(Side, MarkTop, BarWidth, MarkHeight));
        context.FillRectangle(MarkBrush, new Rect(X(_from), MarkTop, Math.Max(2, X(_to) - X(_from)), MarkHeight));
        Write(context, string.Create(CultureInfo.InvariantCulture, $"{_from:0.00} to {_to:0.00} s"), X(_from) + 6, MarkTop + 3, X(_to) - X(_from) > 90 ? Brushes.Black : Brushes.Transparent);
        context.FillRectangle(Accent, new Rect(X(_time) - 1.5, BarTop - 4, 3, BarHeight + 8));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (at.Y >= MarkTop - 2) _markFrom = TimeAt(at.X);
        else _scrubbing = true;
        e.Pointer.Capture(this);
        Follow(at.X);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Follow(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_markFrom is not null) Marked?.Invoke(_from, _to);
        (_scrubbing, _markFrom) = (false, null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        (_scrubbing, _markFrom) = (false, null);
    }

    private void Follow(double x)
    {
        var time = TimeAt(x);
        if (_scrubbing) Scrubbed?.Invoke(time);
        else if (_markFrom is { } start && Math.Abs(time - start) > _length / 500)
        {
            (_from, _to) = (Math.Min(start, time), Math.Max(start, time));
            InvalidateVisual();
        }
    }

    private double BarWidth => Math.Max(1, Bounds.Width - 2 * Side);

    private double X(double time) => Side + time / _length * BarWidth;

    private double TimeAt(double x) => Math.Clamp((x - Side) / BarWidth, 0, 1) * _length;

    private static void Write(DrawingContext context, string text, double x, double y, IBrush brush) =>
        context.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 12, brush), new Point(x, y));
}
