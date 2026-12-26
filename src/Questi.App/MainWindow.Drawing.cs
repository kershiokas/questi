using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private const int MostSketches = 4;

    private static readonly (string Name, StrokeKind Kind)[] Tools =
        [("ARROW", StrokeKind.Arrow), ("CIRCLE", StrokeKind.Circle), ("FREE LINE", StrokeKind.Line)];

    private readonly List<Sketch> _sketches = [];
    private double _drawnAt;
    private bool _drawing;
    private StrokeKind _tool = StrokeKind.Arrow;

    private Drawing? ChosenDrawing => _chosen is { } id ? _notes.Comments.FirstOrDefault(c => c.Id == id)?.Drawing : null;

    private void PrepareDrawing()
    {
        Fill(ToolButtons, Tools, t => t.Name, t =>
        {
            _tool = t.Kind;
            View.Tool = _tool;
        });
        DrawButton.Click += (_, _) => SetDrawing(!_drawing);
        UndoStroke.Click += (_, _) => Undo();
        ClearDrawing.Click += (_, _) => ForgetDrawing();
        View.StrokeDrawn += AddStroke;
        View.CameraChanged += ShowStrokes;
    }

    private void SetDrawing(bool drawing)
    {
        if (drawing && _settingUp)
        {
            if (!MayLeaveSetup()) return;
            StopSetup();
        }
        if (drawing && IsTuning)
        {
            if (!MayLeaveTuning()) return;
            StopTuning();
        }
        _drawing = drawing;
        if (drawing)
        {
            if (_placing) SetPlacing(false);
            SetLayering(false);
            SetPosing(false);
            SetCasting(false);
            var pending = _sketches.Count > 0;
            if (ChosenDrawing is not null) ChoosePart(null);
            _playback.Seek(pending ? _drawnAt : Math.Min(_take!.Length, Math.Round(_playback.Time * Take.FrameRate) / Take.FrameRate));
            ShowPose();
        }
        DrawButton.Classes.Set("chosen", drawing);
        ToolButtons.IsVisible = drawing;
        View.Tool = drawing ? _tool : null;
        ShowHint();
        ShowStrokes();
    }

    private void AddStroke(Stroke stroke)
    {
        if (_sketches.Count == 0) _drawnAt = _playback.Time;
        else if (Math.Abs(_drawnAt - _playback.Time) > 1e-6)
        {
            _playback.Seek(_drawnAt);
            ShowPose();
            Comments.Complain("Add or clear the current drawing first.");
            return;
        }
        var angle = Angle.From(View.Camera);
        var index = _sketches.FindIndex(s => s.Angle.IsLike(angle));
        if (index >= 0) _sketches[index] = _sketches[index] with { Strokes = [.. _sketches[index].Strokes, stroke] };
        else if (_sketches.Count == MostSketches)
        {
            Comments.Complain($"{MostSketches} angles at most.");
            return;
        }
        else _sketches.Add(new Sketch(angle, [stroke]));
        Comments.Complain(null);
        DrawingChanged();
    }

    private void Undo()
    {
        if (_sketches.Count == 0) return;
        var angle = Angle.From(View.Camera);
        var index = _sketches.FindIndex(s => s.Angle.IsLike(angle));
        if (index < 0) index = _sketches.Count - 1;
        var left = _sketches[index].Strokes.SkipLast(1).ToList();
        if (left.Count == 0) _sketches.RemoveAt(index);
        else _sketches[index] = _sketches[index] with { Strokes = left };
        DrawingChanged();
    }

    private void ForgetDrawing()
    {
        _sketches.Clear();
        DrawingChanged();
    }

    private void DrawingChanged()
    {
        Comments.SetDrawing(_sketches.Count == 0 ? null : (_drawnAt, _sketches.Count));
        ShowHint();
        ShowStrokes();
    }

    private Drawing? ReadDrawing() =>
        _sketches.Count == 0 ? null : DrawingReader.Read(Shown!, _drawnAt, [.. _sketches]);

    private void ShowStrokes()
    {
        var pending = _sketches.Count > 0 || _drawing;
        var (sketches, time) = pending ? (_sketches, _drawnAt) : (ChosenDrawing?.Sketches ?? [], ChosenDrawing?.Time ?? 0);
        var angle = Angle.From(View.Camera);
        var here = Math.Abs(time - _playback.Time) < 1e-6 ? sketches.FirstOrDefault(s => s.Angle.IsLike(angle)) : null;
        if (!ReferenceEquals(View.Strokes, here?.Strokes)) View.Strokes = here?.Strokes ?? [];
        SketchBar.IsVisible = sketches.Count > 0;
        UndoStroke.IsVisible = ClearDrawing.IsVisible = _sketches.Count > 0;
        if (SketchButtons.Children.Count != sketches.Count)
            Fill(SketchButtons, Enumerable.Range(0, sketches.Count), i => $"ANGLE {i + 1}", ShowSketch, false);
        Mark(SketchButtons, here is null ? null : SketchButtons.Children[sketches.ToList().IndexOf(here)]);
    }

    private void ShowSketch(int index)
    {
        var pending = _sketches.Count > 0;
        IReadOnlyList<Sketch> sketches = pending ? _sketches : ChosenDrawing?.Sketches ?? [];
        if (index >= sketches.Count) return;
        _playback.Seek(pending ? _drawnAt : ChosenDrawing!.Time);
        ShowPose();
        View.Camera = sketches[index].Angle.ToCamera();
        Mark(ViewButtons, null);
        ShowPose();
    }

    private void ShowHint()
    {
        Hint.Text = _settingUp ? _limiting ? "Click a part to set its limits" : _addingPoint ? "Click a spot on the body or an object" : "Click a limb to name it"
            : _casting ? ChosenCharacter is null ? "Add a character" : "Drag a square to move, the ring to turn"
            : _posing ? "Choose a part, all that hangs on it is saved"
            : _layering ? "Click a part to add or remove it with all that hangs on it, Shift for only that part"
            : _placing ? _choosingLimb is { } choosing ? $"Click a body part for {choosing.Name}{FittingInWords}"
                : ChosenObject is null ? "Add an object" : "Drag a square to move, a ring to turn"
            : !_drawing ? "Drag to turn, scroll to zoom, click a body part to comment, Shift for several, F to zoom on it"
            : _sketches.Count == 0 ? "Drag to draw, right drag to turn"
            : "For depth, turn with the right mouse button and draw it again";
        var asking = _choosingLimb is not null || _addingPoint;
        Hint.FontSize = asking ? 16 : 12;
        Hint.Foreground = !asking ? (Avalonia.Media.IBrush)this.FindResource("Quiet")! : Avalonia.Media.Brushes.White;
    }
}
