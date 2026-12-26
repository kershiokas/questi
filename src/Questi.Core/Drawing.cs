using System.Numerics;
using System.Text.Json.Serialization;

namespace Questi.Core;

public enum StrokeKind
{
    Arrow,
    Circle,
    Line,
}

public sealed record Dot(double X, double Y)
{
    public Vector2 ToVector() => new((float)X, (float)Y);

    public static Dot From(Vector2 place) => new(Math.Round(place.X, 4), Math.Round(place.Y, 4));
}

public sealed record Stroke(StrokeKind Kind, IReadOnlyList<Dot> Dots)
{
    private const float HeadLength = 0.07f;
    private const float ClosedGap = 0.12f;

    [JsonIgnore]
    public Vector2 Start => Dots[0].ToVector();

    [JsonIgnore]
    public Vector2 End => Dots[^1].ToVector();

    [JsonIgnore]
    public float Size => Dots.Max(d => (d.ToVector() - Start).Length());

    [JsonIgnore]
    public bool SurroundsAnArea => Kind == StrokeKind.Circle
        || Kind == StrokeKind.Line && Dots.Count > 8 && (End - Start).Length() < MathF.Min(ClosedGap, Size / 3);

    public IReadOnlyList<Vector2[]> Paths()
    {
        if (Kind == StrokeKind.Line) return [Dots.Select(d => d.ToVector()).ToArray()];
        if (Kind == StrokeKind.Circle)
        {
            var middle = (Start + End) / 2;
            var radius = Vector2.Abs(End - Start) / 2;
            return [Enumerable.Range(0, 49).Select(i => middle + radius * new Vector2(MathF.Cos(i * MathF.Tau / 48), MathF.Sin(i * MathF.Tau / 48))).ToArray()];
        }
        var along = End - Start;
        if (along.Length() < 1e-4f) return [[Start, End]];
        var back = -Vector2.Normalize(along) * MathF.Min(HeadLength, along.Length() / 2);
        var side = new Vector2(-back.Y, back.X) * 0.6f;
        return [[Start, End], [End + back + side, End, End + back - side]];
    }

    public bool Contains(Vector2 place)
    {
        var edge = Paths()[0];
        var inside = false;
        for (int i = 0, j = edge.Length - 1; i < edge.Length; j = i++)
            if (edge[i].Y > place.Y != edge[j].Y > place.Y
                && place.X < (edge[j].X - edge[i].X) * (place.Y - edge[i].Y) / (edge[j].Y - edge[i].Y) + edge[i].X)
                inside = !inside;
        return inside;
    }
}

public sealed record Angle(float Yaw, float Pitch, float Distance, float X, float Y, float Z)
{
    public static Angle From(Camera camera) =>
        new(camera.Yaw, camera.Pitch, camera.Distance, camera.Target.X, camera.Target.Y, camera.Target.Z);

    public bool IsLike(Angle other) => new[] { Yaw - other.Yaw, Pitch - other.Pitch, Distance - other.Distance, X - other.X, Y - other.Y, Z - other.Z }.All(d => MathF.Abs(d) < 1e-3f);

    public Camera ToCamera() => new(Yaw, Pitch, Distance, new Vector3(X, Y, Z));
}

public sealed record Sketch(Angle Angle, IReadOnlyList<Stroke> Strokes);

public sealed record Spot(string? Part, float X, float Y, float Z)
{
    public Vector3 ToVector() => new(X, Y, Z);
}

public sealed record Drawing(double Time, IReadOnlyList<Sketch> Sketches, IReadOnlyList<string> Words, IReadOnlyList<Spot> Spots, Spot? Goal);
