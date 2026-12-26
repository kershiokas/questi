using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Questi.Core;
using Range = Questi.Core.Range;

namespace Questi.App;

public sealed class RangeBar : Control
{
    private const double HandleWidth = 8;
    private const double HandleHeight = 18;
    private const double LineHeight = 2;
    private const double RestHeight = 10;

    private Range _range = Range.Free;
    private bool _isHigh;
    private bool _dragging;

    public RangeBar()
    {
        (Height, Focusable, Cursor) = (26, true, new Cursor(StandardCursorType.Hand));
    }

    public event Action<bool, double>? Moved;
    public event Action<double>? Touched;

    public Range Value
    {
        get => _range;
        set
        {
            _range = value;
            InvalidateVisual();
        }
    }

    public double PlaceOf(double degrees) => HandleWidth / 2 + (Bounds.Width - HandleWidth) * (degrees + Range.Most) / (2 * Range.Most);

    public override void Render(DrawingContext context)
    {
        IBrush Brush(string name) => (IBrush)this.FindResource(name)!;
        var (middle, low, high, rest) = (Bounds.Height / 2, PlaceOf(_range.Low), PlaceOf(_range.High), PlaceOf(0));
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.FillRectangle(Brush("SliderTrackFill"), new Rect(0, middle - LineHeight / 2, Bounds.Width, LineHeight));
        context.FillRectangle(Brush("SliderTrackFill"), new Rect(rest - 0.5, middle - RestHeight / 2, 1, RestHeight));
        context.FillRectangle(Brush("SliderTrackValueFill"), new Rect(low, middle - LineHeight / 2, high - low, LineHeight));
        foreach (var place in new[] { low, high }) context.FillRectangle(Brush("SliderThumbBackground"), new Rect(place - HandleWidth / 2, middle - HandleHeight / 2, HandleWidth, HandleHeight));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var at = e.GetPosition(this).X;
        var (toLow, toHigh) = (Math.Abs(at - PlaceOf(_range.Low)), Math.Abs(at - PlaceOf(_range.High)));
        _isHigh = Math.Abs(toLow - toHigh) < 0.5 ? at >= PlaceOf(0) : toHigh < toLow;
        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
        Focus();
        if (Math.Min(toLow, toHigh) <= HandleWidth) Touched?.Invoke(_isHigh ? _range.High : _range.Low);
        else Drag(at);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) Drag(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Left or Key.Right)) return;
        e.Handled = true;
        Move((_isHigh ? _range.High : _range.Low) + (e.Key == Key.Left ? -1 : 1));
    }

    private void Drag(double at) => Move(Math.Round((at - HandleWidth / 2) / Math.Max(1, Bounds.Width - HandleWidth) * 2 * Range.Most - Range.Most));

    private void Move(double degrees)
    {
        var clean = _isHigh ? Math.Clamp(degrees, 0, Range.Most) : Math.Clamp(degrees, -Range.Most, 0);
        if (clean != (_isHigh ? _range.High : _range.Low)) Moved?.Invoke(_isHigh, clean);
    }
}
