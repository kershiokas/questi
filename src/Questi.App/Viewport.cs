using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Questi.Core;

namespace Questi.App;

public sealed class Viewport : Control
{
    private const double MostPixels = 1_600_000;
    private const float SmallestStroke = 0.02f;

    private readonly Renderer _renderer = new();
    private Picture? _picture;
    private WriteableBitmap? _bitmap;
    private Point? _dragFrom;
    private Point _pressedAt;
    private bool _turning;
    private string? _highlight;
    private StrokeKind? _tool;
    private List<Dot>? _drawn;
    private IReadOnlyList<Stroke> _strokes = [];

    private static readonly IPen StrokeEdge = new Pen(Brushes.Black, 7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen StrokeInk = new Pen(new SolidColorBrush(Color.Parse("#FF3DDB")), 4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private Camera _camera = Camera.Default;
    private Rig? _rig;
    private IReadOnlyDictionary<string, Xf>? _world;
    private float? _floor;

    public event Action? CameraTurned;
    public event Action<string?>? PartClicked;
    public event Action<Stroke>? StrokeDrawn;
    public event Action? CameraChanged;

    public StrokeKind? Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            _drawn = null;
            Cursor = new Cursor(value is null ? StandardCursorType.Arrow : StandardCursorType.Cross);
            InvalidateVisual();
        }
    }

    public IReadOnlyList<Stroke> Strokes
    {
        get => _strokes;
        set
        {
            _strokes = value;
            InvalidateVisual();
        }
    }

    public string? Highlight
    {
        get => _highlight;
        set
        {
            _highlight = value;
            InvalidateVisual();
        }
    }

    public Camera Camera
    {
        get => _camera;
        set
        {
            _camera = value;
            InvalidateVisual();
            CameraChanged?.Invoke();
        }
    }

    public void Show(Rig rig, IReadOnlyDictionary<string, Xf> world, float? floor)
    {
        (_rig, _world, _floor) = (rig, world, floor);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_rig is null || _world is null || Bounds.Width < 2 || Bounds.Height < 2) return;
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var pixels = Bounds.Width * Bounds.Height * scaling * scaling;
        if (pixels > MostPixels) scaling *= Math.Sqrt(MostPixels / pixels);
        var size = new PixelSize(Math.Max(1, (int)(Bounds.Width * scaling)), Math.Max(1, (int)(Bounds.Height * scaling)));
        if (_picture is null || _bitmap is null || _bitmap.PixelSize != size)
        {
            _bitmap?.Dispose();
            _picture = new Picture(size.Width, size.Height);
            _bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }
        _renderer.Draw(_picture, _camera, _rig, _world, _floor, highlight: _highlight);
        Bitmaps.Fill(_bitmap, _picture);
        context.DrawImage(_bitmap, new Rect(0, 0, size.Width, size.Height), new Rect(Bounds.Size));
        using (context.PushClip(new Rect(Bounds.Size)))
            foreach (var stroke in _drawn is { Count: > 1 } && _tool is { } tool ? _strokes.Append(new Stroke(tool, _drawn)) : _strokes)
                DrawStroke(context, stroke);
    }

    private void DrawStroke(DrawingContext context, Stroke stroke)
    {
        var shape = new StreamGeometry();
        using (var open = shape.Open())
            foreach (var path in stroke.Paths())
            {
                open.BeginFigure(ToScreen(path[0]), false);
                foreach (var point in path.Skip(1)) open.LineTo(ToScreen(point));
                open.EndFigure(false);
            }
        context.DrawGeometry(null, StrokeEdge, shape);
        context.DrawGeometry(null, StrokeInk, shape);
    }

    private Point ToScreen(System.Numerics.Vector2 place) =>
        new(Bounds.Width / 2 + place.X * Bounds.Height / 2, Bounds.Height / 2 - place.Y * Bounds.Height / 2);

    private Dot ToDot(Point point)
    {
        var x = Math.Clamp(point.X, 0, Bounds.Width);
        var y = Math.Clamp(point.Y, 0, Bounds.Height);
        return new Dot(Math.Round((x - Bounds.Width / 2) / (Bounds.Height / 2), 4), Math.Round((Bounds.Height / 2 - y) / (Bounds.Height / 2), 4));
    }

    private void Extend(List<Dot> drawn, Dot dot)
    {
        if (_tool != StrokeKind.Line)
        {
            if (drawn.Count > 1) drawn.RemoveAt(1);
            drawn.Add(dot);
        }
        else if ((dot.ToVector() - drawn[^1].ToVector()).Length() > 0.006f) drawn.Add(dot);
    }

    private string? PartAt(Point point) => _picture is null ? null
        : _renderer.PartAt((int)(point.X / Bounds.Width * _picture.Width), (int)(point.Y / Bounds.Height * _picture.Height));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_tool is not null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _drawn = [ToDot(e.GetPosition(this))];
            e.Pointer.Capture(this);
            return;
        }
        _drawn = null;
        _dragFrom = _pressedAt = e.GetPosition(this);
        _turning = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drawn is not null)
        {
            Extend(_drawn, ToDot(e.GetPosition(this)));
            InvalidateVisual();
            return;
        }
        if (_dragFrom is not { } from) return;
        var now = e.GetPosition(this);
        if (!_turning && Point.Distance(now, _pressedAt) < 4) return;
        _turning = true;
        _dragFrom = now;
        Camera = Camera.Orbit((float)(from.X - now.X) * 0.4f, (float)(now.Y - from.Y) * 0.4f);
        CameraTurned?.Invoke();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drawn is { } drawn && _tool is { } tool)
        {
            _drawn = null;
            InvalidateVisual();
            if (drawn.Count > 1 && new Stroke(tool, drawn) is { Size: > SmallestStroke } stroke) StrokeDrawn?.Invoke(stroke);
            return;
        }
        if (_dragFrom is not null && !_turning && _tool is null) PartClicked?.Invoke(PartAt(e.GetPosition(this)));
        _dragFrom = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragFrom = null;
        _drawn = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Camera = Camera.Zoom(MathF.Pow(0.9f, (float)e.Delta.Y));
        e.Handled = true;
    }
}
