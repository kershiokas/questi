using System.Numerics;

namespace Questi.Core;

public static class DrawingSheet
{
    public const int ExtraAngles = 3;

    private const int Columns = 3;
    private const int Cell = 400;
    private const int MostHeight = 2400;
    private const double LeastTurnApart = 40;
    private const double ClearlySeen = 0.2;
    private const float ZoomedShare = 0.5f;

    private static readonly (string Name, float Yaw, float Pitch)[] Candidates =
    [
        ("right", 90, 5), ("left", 270, 5), ("top", 0, 89), ("front", 180, 5), ("back", 0, 5),
        ("front right", 135, 25), ("front left", 225, 25), ("back right", 45, 25), ("back left", 315, 25),
        ("low front right", 135, -30), ("low front left", 225, -30),
    ];

    public static (Picture Picture, IReadOnlyList<string> Angles) Draw(Take take, Drawing drawing)
    {
        var world = take.Place(drawing.Time);
        var body = take.Body.Outline(world, false).ToList();
        var renderer = new Renderer();
        var cells = new List<(string Name, Picture Picture)>();
        for (var i = 0; i < drawing.Sketches.Count; i++)
            cells.Add(($"drawing {i + 1}", DrawSketch(renderer, take, world, body, drawing.Sketches[i])));
        var around = drawing.Spots.Select(s => s.ToVector()).Concat(drawing.Goal is { } goal ? [goal.ToVector()] : [])
            .Concat(ZoomOf(take, body, drawing)?.Around(world) ?? body).ToList();
        foreach (var (name, camera) in ChooseAngles(renderer, take, world, around, drawing))
            cells.Add((name, DrawExtra(renderer, take, world, camera, drawing)));

        var columns = Math.Min(Columns, cells.Count);
        var rows = (cells.Count + columns - 1) / columns;
        var sheet = new Picture(columns * (Cell + Paint.Gap) - Paint.Gap, rows * (Cell + Paint.LabelHeight + Paint.Gap) - Paint.Gap);
        Array.Fill(sheet.Pixels, Paint.GapColor);
        (int Left, int Top) Place(int i) => (i % columns * (Cell + Paint.Gap), i / columns * (Cell + Paint.LabelHeight + Paint.Gap));
        for (var i = 0; i < cells.Count; i++)
            Paint.Copy(cells[i].Picture, 0, 0, sheet, Place(i).Left, Place(i).Top + Paint.LabelHeight, Cell, Cell);
        Paint.On(sheet, canvas =>
        {
            for (var i = 0; i < cells.Count; i++)
                Paint.Label(canvas, Place(i).Left, Place(i).Top, Cell, $"{Paint.Seconds(drawing.Time)}  {cells[i].Name}", i < drawing.Sketches.Count);
        });
        return (sheet, cells.Select(c => c.Name).ToList());
    }

    private static Zoom? ZoomOf(Take take, List<Vector3> body, Drawing drawing) =>
        drawing.Sketches.All(s => s.Angle.Distance < Camera.Fit(body, s.Angle.Yaw, s.Angle.Pitch).Distance * ZoomedShare)
            ? Zoom.OnSmall(take.Body, drawing.Spots.Select(s => s.Part).OfType<string>().Distinct().ToList()) : null;

    private static Picture DrawSketch(Renderer renderer, Take take, Dictionary<string, Xf> world, List<Vector3> body, Sketch sketch)
    {
        var camera = sketch.Angle.ToCamera();
        var strokes = sketch.Strokes.SelectMany(s => s.Paths()).SelectMany(p => p).ToList();
        var seen = body.Select(p => DrawingReader.Project(camera, p)).OfType<Vector2>()
            .Select(p => Vector2.Clamp(p, new Vector2(-1.2f), new Vector2(1.2f))).Concat(strokes).ToList();
        var (low, high) = (seen.Aggregate(Vector2.Min), seen.Aggregate(Vector2.Max));
        var middle = (low + high) / 2;
        var half = MathF.Max(MathF.Max(high.X - low.X, high.Y - low.Y) / 2 * 1.08f, 2f * Cell / MostHeight);
        var perUnit = Cell / 2f / half;
        var reach = Vector2.Abs(middle) + new Vector2(half);
        var whole = new Picture((int)MathF.Ceiling(reach.X * perUnit) * 2 + 2, (int)MathF.Ceiling(reach.Y * perUnit) * 2 + 2);
        renderer.Draw(whole, camera, take.Body, world, take.Floor, unitsHigh: whole.Height / 2f / perUnit);
        var left = (int)(whole.Width / 2f + middle.X * perUnit - Cell / 2f);
        var top = (int)(whole.Height / 2f - middle.Y * perUnit - Cell / 2f);
        left = Math.Clamp(left, 0, whole.Width - Cell);
        top = Math.Clamp(top, 0, whole.Height - Cell);
        var cell = new Picture(Cell, Cell);
        Paint.Copy(whole, left, top, cell, 0, 0, Cell, Cell);
        Paint.On(cell, canvas =>
        {
            foreach (var path in sketch.Strokes.SelectMany(s => s.Paths()))
                Paint.Path(canvas, path.Select(p => new Vector2(
                    whole.Width / 2f + p.X * perUnit - left, whole.Height / 2f - p.Y * perUnit - top)).ToList());
        });
        return cell;
    }

    private static Picture DrawExtra(Renderer renderer, Take take, Dictionary<string, Xf> world, Camera camera, Drawing drawing)
    {
        var cell = new Picture(Cell, Cell);
        renderer.Draw(cell, camera, take.Body, world, take.Floor, highlight: drawing.Spots.FirstOrDefault()?.Part is { } part ? [part] : null);
        Vector2? OnCell(Spot spot) => DrawingReader.Project(camera, spot.ToVector()) is { } p
            ? new Vector2(Cell / 2f + p.X * Cell / 2f, Cell / 2f - p.Y * Cell / 2f) : null;
        Paint.On(cell, canvas =>
        {
            if (drawing.Goal is { } goal && drawing.Spots.Count > 0 && OnCell(drawing.Spots[0]) is { } from && OnCell(goal) is { } to)
                foreach (var path in new Stroke(StrokeKind.Arrow, [Dot.From(from / Cell), Dot.From(to / Cell)]).Paths())
                    Paint.Path(canvas, path.Select(p => p * Cell).ToList());
            foreach (var spot in drawing.Spots)
                if (OnCell(spot) is { } place) Paint.Mark(canvas, place);
        });
        return cell;
    }

    private static IEnumerable<(string Name, Camera Camera)> ChooseAngles(
        Renderer renderer, Take take, Dictionary<string, Xf> world, List<Vector3> around, Drawing drawing)
    {
        var taken = drawing.Sketches.Select(s => s.Angle.ToCamera().Forward).ToList();
        var small = new Picture(160, 160);
        var wanted = drawing.Spots.Select(s => s.Part).OfType<string>().Distinct().ToList();
        var rated = Candidates.Select(c =>
        {
            var camera = Camera.Fit(around, c.Yaw, c.Pitch);
            renderer.Draw(small, camera, take.Body, world, null);
            return (c.Name, Camera: camera, Seen: wanted.Select(part => PixelsOf(renderer, small, part)).ToArray());
        }).ToList();
        var most = wanted.Select((_, i) => rated.Max(r => r.Seen[i])).ToArray();
        var ordered = rated.OrderBy(r => r.Seen.Where((seen, i) => seen < most[i] * ClearlySeen).Count()).ToList();
        for (var round = 0; round < ExtraAngles; round++)
        {
            var next = ordered.FirstOrDefault(c => taken.All(t => TurnApart(t, c.Camera.Forward) >= LeastTurnApart));
            if (next.Camera is null) yield break;
            taken.Add(next.Camera.Forward);
            yield return (next.Name, next.Camera);
        }
    }

    private static double TurnApart(Vector3 a, Vector3 b) =>
        Math.Acos(Math.Clamp(Math.Abs(Vector3.Dot(a, b)), 0, 1)) * 180 / Math.PI;

    private static int PixelsOf(Renderer renderer, Picture picture, string part)
    {
        var count = 0;
        for (var y = 0; y < picture.Height; y++)
            for (var x = 0; x < picture.Width; x++)
                if (renderer.PartAt(x, y) == part) count++;
        return count;
    }
}
