using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Questi.Core;

namespace Questi.App;

public sealed class CropView : Control
{
    private static readonly IBrush Outside = new SolidColorBrush(Color.Parse("#A0101216"));
    private static readonly IPen Edge = new Pen(new SolidColorBrush(Color.Parse("#E5383B")), 2);

    private WriteableBitmap? _bitmap;
    private Point? _from;
    private Crop _crop = Crop.Whole;

    public event Action<Crop>? Cropped;

    public CropView() => Cursor = new Cursor(StandardCursorType.Cross);

    public Crop Crop
    {
        get => _crop;
        set
        {
            _crop = value;
            InvalidateVisual();
        }
    }

    public void Show(Picture? picture)
    {
        _bitmap?.Dispose();
        _bitmap = picture is null ? null : Bitmaps.From(picture);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_bitmap is null) return;
        var place = Place();
        context.DrawImage(_bitmap, new Rect(_bitmap.Size), place);
        if (_crop == Crop.Whole) return;
        var inside = new Rect(place.X + _crop.X * place.Width, place.Y + _crop.Y * place.Height, _crop.Width * place.Width, _crop.Height * place.Height);
        context.FillRectangle(Outside, new Rect(place.X, place.Y, place.Width, inside.Y - place.Y));
        context.FillRectangle(Outside, new Rect(place.X, inside.Bottom, place.Width, Math.Max(0, place.Bottom - inside.Bottom)));
        context.FillRectangle(Outside, new Rect(place.X, inside.Y, inside.X - place.X, inside.Height));
        context.FillRectangle(Outside, new Rect(inside.Right, inside.Y, Math.Max(0, place.Right - inside.Right), inside.Height));
        context.DrawRectangle(Edge, inside);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_bitmap is null) return;
        _from = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_from is { } from && Between(from, e.GetPosition(this)) is { IsUsable: true } crop) Crop = crop;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_from is { } from && Between(from, e.GetPosition(this)) is { IsUsable: true } crop)
        {
            Crop = crop;
            Cropped?.Invoke(crop);
        }
        _from = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _from = null;
    }

    private Crop Between(Point a, Point b)
    {
        var place = Place();
        return Crop.Between((a.X - place.X) / place.Width, (a.Y - place.Y) / place.Height, (b.X - place.X) / place.Width, (b.Y - place.Y) / place.Height);
    }

    private Rect Place()
    {
        var size = _bitmap!.Size;
        var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        return new Rect((Bounds.Width - size.Width * scale) / 2, (Bounds.Height - size.Height * scale) / 2, size.Width * scale, size.Height * scale);
    }
}
