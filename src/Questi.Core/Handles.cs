using System.Numerics;

namespace Questi.Core;

public enum HandleKind
{
    Move,
    Turn,
}

public readonly record struct Handle(HandleKind Kind, int Axis);

public static class Handles
{
    private const int RingSteps = 48;
    private const float RingShare = 0.07f;
    private const float ArrowShare = 0.105f;
    private const float EdgeOn = 0.12f;

    public static IReadOnlyList<Handle> All { get; } =
        [new(HandleKind.Move, 0), new(HandleKind.Move, 1), new(HandleKind.Move, 2), new(HandleKind.Turn, 0), new(HandleKind.Turn, 1), new(HandleKind.Turn, 2)];

    public static IReadOnlyList<Vector3> Shape(Camera camera, Xf place, Handle handle)
    {
        var axis = place.Turn(Unit(handle.Axis));
        var facing = MathF.Abs(Vector3.Dot(axis, Vector3.Normalize(place.Position - camera.Eye)));
        var (ring, arrow) = (camera.Distance * RingShare, camera.Distance * ArrowShare);
        if (handle.Kind == HandleKind.Move) return facing > 1 - EdgeOn / 4 ? [] : [place.Position + axis * ring, place.Position + axis * arrow];
        if (facing < EdgeOn) return [];
        var (a, b) = (place.Turn(Unit((handle.Axis + 1) % 3)), place.Turn(Unit((handle.Axis + 2) % 3)));
        return Enumerable.Range(0, RingSteps + 1).Select(i => i * MathF.Tau / RingSteps)
            .Select(t => place.Position + (a * MathF.Cos(t) + b * MathF.Sin(t)) * ring).ToList();
    }

    public static Handle? Find(Camera camera, Xf place, Vector2 mouse, float reach, IReadOnlyList<Handle>? among = null)
    {
        Handle? found = null;
        foreach (var handle in among ?? All)
        {
            var points = Shape(camera, place, handle).Select(p => DrawingReader.Project(camera, p)).ToList();
            for (var i = 1; i < points.Count; i++)
            {
                if (points[i - 1] is not { } from || points[i] is not { } to) continue;
                var distance = Distance(mouse, from, to);
                if (distance < reach) (found, reach) = (handle, distance);
            }
        }
        return found;
    }

    public static Xf Drag(Camera camera, Xf start, Handle handle, Vector2 from, Vector2 to)
    {
        var axis = start.Turn(Unit(handle.Axis));
        if (handle.Kind == HandleKind.Move)
            return Along(camera, start.Position, axis, from) is { } a && Along(camera, start.Position, axis, to) is { } b
                ? start with { Position = start.Position + axis * (b - a) } : start;
        if (OnPlane(camera, start.Position, axis, from) is not { } first || OnPlane(camera, start.Position, axis, to) is not { } last) return start;
        var angle = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(first, last)), Vector3.Dot(first, last));
        return start with { Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, angle) * start.Rotation) };
    }

    private static Vector3 Unit(int axis) => axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

    private static Vector3 Ray(Camera camera, Vector2 mouse)
    {
        var (right, up) = camera.Sides;
        return Vector3.Normalize(camera.Forward + (right * mouse.X + up * mouse.Y) * Camera.Slope);
    }

    private static float? Along(Camera camera, Vector3 center, Vector3 axis, Vector2 mouse)
    {
        var ray = Ray(camera, mouse);
        var between = center - camera.Eye;
        var share = Vector3.Dot(axis, ray);
        var below = 1 - share * share;
        return below < 1e-4f ? null : (share * Vector3.Dot(ray, between) - Vector3.Dot(axis, between)) / below;
    }

    private static Vector3? OnPlane(Camera camera, Vector3 center, Vector3 axis, Vector2 mouse)
    {
        var ray = Ray(camera, mouse);
        var toward = Vector3.Dot(axis, ray);
        if (MathF.Abs(toward) < 1e-3f) return null;
        var spoke = camera.Eye + ray * (Vector3.Dot(axis, center - camera.Eye) / toward) - center;
        return spoke.LengthSquared() < 1e-8f ? null : spoke;
    }

    private static float Distance(Vector2 point, Vector2 from, Vector2 to)
    {
        var along = to - from;
        var share = along.LengthSquared() < 1e-9f ? 0 : Math.Clamp(Vector2.Dot(point - from, along) / along.LengthSquared(), 0, 1);
        return (from + along * share - point).Length();
    }
}
