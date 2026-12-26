using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Questi.Core;

namespace Questi.App;

public sealed record PointMark(int Id, Xf Place, string Name, bool Chosen);

public sealed record Spot(Hit Hit, System.Numerics.Vector3? Outward);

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
    private IReadOnlyList<string> _highlight = [];
    private StrokeKind? _tool;
    private List<Dot>? _drawn;
    private IReadOnlyList<Stroke> _strokes = [];

    private static readonly IPen StrokeEdge = new Pen(Brushes.Black, 7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen StrokeInk = new Pen(new SolidColorBrush(Color.Parse("#FF3DDB")), 4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IBrush[] AxisColors = [new SolidColorBrush(Color.Parse("#FF5A5F")), new SolidColorBrush(Color.Parse("#6FD66F")), new SolidColorBrush(Color.Parse("#5AA9FF"))];
    private static readonly IBrush TipColor = new SolidColorBrush(Color.Parse("#FFD63C"));
    private static readonly IPen TipEdge = new Pen(Brushes.Black, 2);
    private const double HandleReach = 9;
    private const double MarkReach = 10;
    private const float ArrowLength = 0.45f;
    private static readonly IPen MarkArrow = new Pen(TipColor, 2.5);
    private static readonly Typeface Face = new("Bahnschrift, Segoe UI");
    private const double TargetSize = 7;
    private static readonly IPen TargetEdge = new Pen(Brushes.Black, 5);
    private static readonly IPen TargetMet = new Pen(TipColor, 2);
    private static readonly IPen PathLine = new Pen(TipColor, 1.5, new DashStyle([4, 3], 0));
    private static readonly IPen TargetMissed = new Pen(new SolidColorBrush(Color.Parse("#FF3B3F")), 2);
    private IReadOnlyList<PointMark> _marks = [];
    private IReadOnlyList<ReachTarget> _targets = [];
    private IReadOnlyList<TurnTarget> _turns = [];
    private IReadOnlyDictionary<string, uint>? _tints;
    private Xf? _handlesAt;
    private Handle? _hovered;
    private (Handle Handle, Xf Start, System.Numerics.Vector2 From)? _grabbed;
    private Camera _camera = Camera.Default;
    private Camera _free = Camera.Default;
    private System.Numerics.Vector3 _follow;
    private Rig? _rig;
    private Rig? _missFor;
    private double _smallMiss;
    private IReadOnlyDictionary<string, Xf>? _world;
    private float? _floor;

    public event Action? CameraTurned;
    public event Action<string?>? PartClicked;
    public event Action<Stroke>? StrokeDrawn;
    public event Action? CameraChanged;
    public event Action<Xf>? HandleDragged;
    public event Action? HandleReleased;
    public event Action<int>? MarkClicked;

    public Spot? Clicked { get; private set; }

    public bool Adding { get; private set; }

    public IReadOnlyList<PointMark> Marks
    {
        get => _marks;
        set
        {
            _marks = value;
            InvalidateVisual();
        }
    }

    public IReadOnlyList<ReachTarget> Targets
    {
        get => _targets;
        set
        {
            if (_targets.Count == 0 && value.Count == 0) return;
            _targets = value;
            InvalidateVisual();
        }
    }

    public IReadOnlyList<TurnTarget> Turns
    {
        get => _turns;
        set
        {
            if (_turns.Count == 0 && value.Count == 0) return;
            _turns = value;
            InvalidateVisual();
        }
    }

    public IReadOnlyDictionary<string, uint>? Tints
    {
        get => _tints;
        set
        {
            _tints = value;
            InvalidateVisual();
        }
    }

    public System.Numerics.Vector3? TipAt { get; set; }

    public IReadOnlyList<Handle> HandleChoice { get; set; } = Handles.All;

    public Xf? HandlesAt
    {
        get => _handlesAt;
        set
        {
            _handlesAt = value;
            InvalidateVisual();
        }
    }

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

    public IReadOnlyList<string> Highlight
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
            _free = value with { Target = value.Target - _follow };
            InvalidateVisual();
            CameraChanged?.Invoke();
        }
    }

    public System.Numerics.Vector3 FloorShift { get; set; }

    public System.Numerics.Vector3 Follow
    {
        get => _follow;
        set
        {
            if (value == _follow) return;
            _follow = value;
            _camera = _free with { Target = _free.Target + value };
            InvalidateVisual();
        }
    }

    public void Show(Rig rig, IReadOnlyDictionary<string, Xf> world, float? floor)
    {
        if (!ReferenceEquals(_missFor, rig)) (_missFor, _smallMiss) = (rig, MotionCheck.SmallMissOn(rig));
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
        _renderer.Draw(_picture, _camera, _rig, _world, _floor, highlight: _highlight, tints: _tints, floorMiddle: _follow, floorShift: FloorShift);
        Bitmaps.Fill(_bitmap, _picture);
        context.DrawImage(_bitmap, new Rect(0, 0, size.Width, size.Height), new Rect(Bounds.Size));
        using (context.PushClip(new Rect(Bounds.Size)))
            foreach (var stroke in _drawn is { Count: > 1 } && _tool is { } tool ? _strokes.Append(new Stroke(tool, _drawn)) : _strokes)
                DrawStroke(context, stroke);
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            foreach (var turn in _turns) DrawTurn(context, turn);
            foreach (var target in _targets) DrawTarget(context, target);
            foreach (var mark in _marks) DrawMark(context, mark);
        }
        if (_handlesAt is not { } place) return;
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            foreach (var handle in HandleChoice) DrawHandle(context, place, handle);
            if (TipAt is { } tip && DrawingReader.Project(_camera, tip) is { } end) context.DrawEllipse(TipColor, TipEdge, ToScreen(end), 6, 6);
        }
    }

    private void DrawTurn(DrawingContext context, TurnTarget turn)
    {
        if (DrawingReader.Project(_camera, turn.From) is not { } from || DrawingReader.Project(_camera, turn.To) is not { } to) return;
        context.DrawLine(TargetEdge, ToScreen(from), ToScreen(to));
        context.DrawLine(turn.Missing > MotionCheck.SmallTurnMiss ? TargetMissed : TargetMet, ToScreen(from), ToScreen(to));
    }

    private void DrawTarget(DrawingContext context, ReachTarget target)
    {
        foreach (var (from, to) in (target.Path ?? []).Zip((target.Path ?? []).Skip(1)))
            if (DrawingReader.Project(_camera, from) is { } start && DrawingReader.Project(_camera, to) is { } stop) context.DrawLine(PathLine, ToScreen(start), ToScreen(stop));
        if (DrawingReader.Project(_camera, target.Place) is not { } at) return;
        var (middle, missed) = (ToScreen(at), target.Missing > _smallMiss);
        var end = missed && DrawingReader.Project(_camera, target.Now) is { } now ? ToScreen(now) : (Point?)null;
        var square = new Rect(middle.X - TargetSize, middle.Y - TargetSize, 2 * TargetSize, 2 * TargetSize);
        foreach (var pen in new[] { TargetEdge, missed ? TargetMissed : TargetMet })
        {
            context.DrawRectangle(null, pen, square);
            if (end is { } point) context.DrawLine(pen, middle, point);
        }
    }

    private void DrawMark(DrawingContext context, PointMark mark)
    {
        if (DrawingReader.Project(_camera, mark.Place.Position) is not { } at) return;
        var middle = ToScreen(at);
        if (DrawingReader.Project(_camera, mark.Place.Position - mark.Place.Turn(System.Numerics.Vector3.UnitZ) * ArrowLength) is { } end)
            context.DrawLine(MarkArrow, middle, ToScreen(end));
        context.DrawEllipse(mark.Chosen ? Brushes.White : TipColor, TipEdge, middle, 6, 6);
        var name = new FormattedText(mark.Name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 13, Brushes.White);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#C01C1F25")), new Rect(middle.X + 10, middle.Y - 20, name.Width + 8, name.Height + 2));
        context.DrawText(name, new Point(middle.X + 14, middle.Y - 19));
    }

    private PointMark? MarkAt(Point point) => _marks
        .Select(m => (Mark: m, Away: DrawingReader.Project(_camera, m.Place.Position) is { } at ? Point.Distance(ToScreen(at), point) : double.MaxValue))
        .Where(m => m.Away <= MarkReach).OrderBy(m => m.Away).FirstOrDefault().Mark;

    private void DrawHandle(DrawingContext context, Xf place, Handle handle)
    {
        var points = Handles.Shape(_camera, place, handle).Select(p => DrawingReader.Project(_camera, p)).ToList();
        var active = _grabbed is { } grabbed ? grabbed.Handle == handle : _hovered == handle;
        var pen = new Pen(active ? Brushes.White : AxisColors[handle.Axis], active ? 4 : 2.5);
        for (var i = 1; i < points.Count; i++)
            if (points[i - 1] is { } from && points[i] is { } to) context.DrawLine(pen, ToScreen(from), ToScreen(to));
        if (handle.Kind != HandleKind.Move || points.Count == 0 || points[^1] is not { } end) return;
        var tip = ToScreen(end);
        context.FillRectangle(active ? Brushes.White : AxisColors[handle.Axis], new Rect(tip.X - 5, tip.Y - 5, 10, 10));
    }

    private Handle? HandleAt(Point point) => _handlesAt is { } place && Bounds.Height > 0
        ? Handles.Find(_camera, place, ToDot(point).ToVector(), (float)(HandleReach / (Bounds.Height / 2)), HandleChoice) : null;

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

    private Spot? SpotAt(Point point)
    {
        if (_picture is null) return null;
        var (x, y) = ((int)(point.X / Bounds.Width * _picture.Width), (int)(point.Y / Bounds.Height * _picture.Height));
        return _renderer.HitAt(x, y) is { } hit ? new Spot(hit, _renderer.OutwardAt(x, y)) : null;
    }

    private void Click(Point point)
    {
        if (MarkAt(point) is { } mark)
        {
            MarkClicked?.Invoke(mark.Id);
            return;
        }
        Clicked = SpotAt(point);
        PartClicked?.Invoke(Clicked?.Hit.Part);
    }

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
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && HandleAt(e.GetPosition(this)) is { } handle)
        {
            _grabbed = (handle, _handlesAt!.Value, ToDot(e.GetPosition(this)).ToVector());
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }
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
        if (_grabbed is { } grabbed)
        {
            HandleDragged?.Invoke(Handles.Drag(_camera, grabbed.Start, grabbed.Handle, grabbed.From, ToDot(e.GetPosition(this)).ToVector()));
            return;
        }
        if (_dragFrom is null && _handlesAt is not null && HandleAt(e.GetPosition(this)) is var hovered && hovered != _hovered)
        {
            _hovered = hovered;
            InvalidateVisual();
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
        if (_grabbed is not null)
        {
            LetGo();
            return;
        }
        if (_drawn is { } drawn && _tool is { } tool)
        {
            _drawn = null;
            InvalidateVisual();
            if (drawn.Count > 1 && new Stroke(tool, drawn) is { Size: > SmallestStroke } stroke) StrokeDrawn?.Invoke(stroke);
            return;
        }
        Adding = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0;
        if (_dragFrom is not null && !_turning && _tool is null) Click(e.GetPosition(this));
        _dragFrom = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_grabbed is not null) LetGo();
        _dragFrom = null;
        _drawn = null;
    }

    private void LetGo()
    {
        _grabbed = null;
        InvalidateVisual();
        HandleReleased?.Invoke();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Camera = Camera.Zoom(MathF.Pow(0.9f, (float)e.Delta.Y), _rig?.Size ?? 1);
        e.Handled = true;
    }
}
