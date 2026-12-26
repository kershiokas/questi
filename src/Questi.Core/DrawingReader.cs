using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public static class DrawingReader
{
    private const int Height = 720;
    private const float NearbyReach = 0.12f;
    private const double WidestDisagreement = 0.7;
    private const double SmallestTurnBetween = 25;
    private const float SameStart = 1.3f;

    private sealed record Look(Camera Camera, Renderer Renderer, Picture Picture)
    {
        public Hit? At(Vector2 place) => Renderer.HitAt(ToPixel(place.X, Picture.Width, 1), ToPixel(place.Y, Picture.Height, -1));

        public Hit? Near(Vector2 place)
        {
            if (At(place) is { } direct) return direct;
            for (var reach = 0.01f; reach <= NearbyReach; reach += 0.01f)
                for (var step = 0; step < 24; step++)
                {
                    var turn = step * MathF.Tau / 24;
                    if (At(place + reach * new Vector2(MathF.Cos(turn), MathF.Sin(turn))) is { } hit) return hit;
                }
            return null;
        }

        private static int ToPixel(float place, int size, int direction) => (int)MathF.Floor(size / 2f + direction * place * Height / 2f);
    }

    private sealed record Arrow(Camera Camera, Spot From, Vector2 End);

    public static Drawing Read(Take take, double time, IReadOnlyList<Sketch> sketches)
    {
        var world = take.Place(time);
        var words = new List<string>();
        var spots = new List<Spot>();
        var arrows = new List<Arrow>();
        foreach (var sketch in sketches)
        {
            var look = LookAt(take, world, sketch);
            var start = sketches.Count > 1 ? $"Seen from {Side(look.Camera)}: " : "";
            foreach (var stroke in sketch.Strokes)
            {
                var (text, spot) = stroke.SurroundsAnArea ? ReadArea(look, stroke) : ReadWay(look, stroke, sketches.Count == 1);
                words.Add(start + text);
                if (spot is null) continue;
                spots.Add(spot);
                if (stroke.Kind == StrokeKind.Arrow) arrows.Add(new Arrow(look.Camera, spot, stroke.End));
            }
            if (sketches.Count == 1) words.Add($"Seen from {Side(look.Camera)}.");
        }
        var goal = Together(arrows, words);
        return new Drawing(time, sketches, words, spots, goal);
    }

    public static Vector2? Project(Camera camera, Vector3 point)
    {
        var (right, up) = camera.Sides;
        var depth = Vector3.Dot(point - camera.Eye, camera.Forward);
        if (depth < camera.Near) return null;
        return new Vector2(Vector3.Dot(point - camera.Eye, right), Vector3.Dot(point - camera.Eye, up)) / (depth * Camera.Slope);
    }

    private static Look LookAt(Take take, Dictionary<string, Xf> world, Sketch sketch)
    {
        var widest = sketch.Strokes.SelectMany(s => s.Dots).Max(d => Math.Abs(d.X));
        var picture = new Picture((int)(Height * Math.Clamp(widest + 0.2, 1, 4)), Height);
        var renderer = new Renderer();
        var camera = sketch.Angle.ToCamera();
        renderer.Draw(picture, camera, take.Body, world, null);
        return new Look(camera, renderer, picture);
    }

    private static (string Text, Spot? Spot) ReadArea(Look look, Stroke stroke)
    {
        var inside = new Dictionary<string, int>();
        var whole = new Dictionary<string, int>();
        const int step = 4;
        for (var y = 0; y < Height; y += step)
            for (var x = 0; x < look.Picture.Width; x += step)
            {
                if (look.Renderer.PartAt(x, y) is not { } part) continue;
                whole[part] = whole.GetValueOrDefault(part) + 1;
                var place = new Vector2(x - look.Picture.Width / 2f, Height / 2f - y) / (Height / 2f);
                if (stroke.Contains(place)) inside[part] = inside.GetValueOrDefault(part) + 1;
            }
        var total = inside.Values.Sum();
        var circled = inside.Where(p => p.Value * 2 >= whole[p.Key] || p.Value * 5 >= total)
            .OrderByDescending(p => p.Value).Select(p => p.Key).ToList();
        if (circled.Count == 0) return ("Circle around empty space next to the body.", null);
        var middle = stroke.Paths()[0].Aggregate(Vector2.Zero, (sum, p) => sum + p) / stroke.Paths()[0].Length;
        var hit = look.Near(middle);
        return ($"Circle around {Listed(circled)}.", hit is { } found ? ToSpot(found) : null);
    }

    private static (string Text, Spot? Spot) ReadWay(Look look, Stroke stroke, bool alone)
    {
        var name = stroke.Kind == StrokeKind.Arrow ? "Arrow" : "Line";
        if (look.Near(stroke.Start) is not { } start) return ($"{name} that starts in empty space next to the body.", null);
        var depth = Vector3.Dot(start.Point - look.Camera.Eye, look.Camera.Forward);
        var (right, up) = look.Camera.Sides;
        var across = (stroke.End - stroke.Start) * depth * Camera.Slope;
        var move = right * across.X + up * across.Y;
        var text = $"{name} from {start.Part}{Directions(move)}";
        if (stroke.Kind == StrokeKind.Line)
        {
            var over = stroke.Dots.Select(d => look.At(d.ToVector())?.Part).OfType<string>().Where(p => p != start.Part).Distinct().ToList();
            if (over.Count > 0) text += $", passing {Listed(over)}";
        }
        else if (look.At(stroke.End) is { } end && end.Part != start.Part) text += $", ending on {end.Part}";
        text += ".";
        if (alone && stroke.Kind == StrokeKind.Arrow) text += $" {Unknown(look.Camera)} cannot be told from this angle.";
        return (text, ToSpot(start));
    }

    private static Spot? Together(List<Arrow> arrows, List<string> words)
    {
        for (var i = 0; i < arrows.Count; i++)
            for (var j = i + 1; j < arrows.Count; j++)
            {
                var (a, b) = (arrows[i], arrows[j]);
                if ((a.From.ToVector() - b.From.ToVector()).Length() > SameStart) continue;
                var from = a.From.Part == b.From.Part ? a.From.Part : $"{a.From.Part} and {b.From.Part}";
                var (first, second) = (Ray(a), Ray(b));
                var cosine = Vector3.Dot(first, second);
                if (Math.Acos(Math.Clamp(Math.Abs(cosine), 0, 1)) * 180 / Math.PI < SmallestTurnBetween) continue;
                var between = a.Camera.Eye - b.Camera.Eye;
                var spread = 1 - cosine * cosine;
                var along = (cosine * Vector3.Dot(second, between) - Vector3.Dot(first, between)) / spread;
                var alongOther = (Vector3.Dot(second, between) - cosine * Vector3.Dot(first, between)) / spread;
                var (one, other) = (a.Camera.Eye + first * along, b.Camera.Eye + second * alongOther);
                var gap = (one - other).Length();
                if (gap > WidestDisagreement)
                {
                    words.Add(Text($"The two arrows from {from} do not meet, they are {gap:0.0} apart. Read them one by one."));
                    return null;
                }
                var goal = (one + other) / 2;
                var start = (a.From.ToVector() + b.From.ToVector()) / 2;
                words.Add(Text($"Both arrows together: from {from}{Directions(goal - start)}. The end is at right {goal.X:0.0}, up {goal.Y:0.0}, forward {-goal.Z:0.0} from the middle of the body, and the arrows agree to {gap:0.0}."));
                return new Spot(null, goal.X, goal.Y, goal.Z);
            }
        return null;
    }

    private static Vector3 Ray(Arrow arrow)
    {
        var (right, up) = arrow.Camera.Sides;
        return Vector3.Normalize(arrow.Camera.Forward + (right * arrow.End.X + up * arrow.End.Y) * Camera.Slope);
    }

    private static string Directions(Vector3 move)
    {
        var length = move.Length();
        var named = new[]
            {
                (Name: move.Y > 0 ? "up" : "down", Amount: Math.Abs(move.Y)),
                (Name: move.X > 0 ? "to its own right" : "to its own left", Amount: Math.Abs(move.X)),
                (Name: move.Z < 0 ? "forward" : "back", Amount: Math.Abs(move.Z)),
            }
            .Where(d => d.Amount > length * 0.25 && d.Amount >= 0.05).OrderByDescending(d => d.Amount).ToList();
        return named.Count == 0 ? "" : Text($", {length:0.0} long: ") + string.Join(", ", named.Select(d => Text($"{d.Name} {d.Amount:0.0}")));
    }

    private static string Unknown(Camera camera)
    {
        var view = Vector3.Abs(camera.Forward);
        return view.Y > view.X && view.Y > view.Z ? "How far up or down"
            : view.X > view.Z ? "How far left or right" : "How far forward or back";
    }

    public static string Side(Camera camera)
    {
        if (camera.Pitch > 65) return "above";
        if (camera.Pitch < -65) return "below";
        string[] sides = ["behind", "behind, on its right", "its right", "the front, on its right", "the front", "the front, on its left", "its left", "behind, on its left"];
        var side = sides[(int)Math.Round(((camera.Yaw % 360 + 360) % 360) / 45) % 8];
        return camera.Pitch > 25 ? side + ", from above" : camera.Pitch < -15 ? side + ", from below" : side;
    }

    private static Spot ToSpot(Hit hit) => new(hit.Part, hit.Point.X, hit.Point.Y, hit.Point.Z);

    private static string Listed(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names.SkipLast(1)) + " and " + names[^1];

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
