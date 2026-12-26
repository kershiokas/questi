using System.Numerics;

namespace Questi.Core;

public sealed record Camera(float Yaw, float Pitch, float Distance, Vector3 Target)
{
    public const float FieldOfView = 35;

    public const float SideYaw = 112;

    public static Camera Default { get; } = new(150, 12, 13, new Vector3(0, -0.4f, 0));

    private const float UsualRoom = 1.3f;

    private const float NearLimit = 0.1f;
    private const float ClosestShareOfBody = 0.03f;
    private const float FurthestShareOfBody = 6;

    public static Camera StartFor(Rig body, IReadOnlyDictionary<string, Xf> world)
    {
        var points = body.Outline(body.Members.Count > 0 ? world : body.RestOnItsOwn(), false).ToList();
        if (points.Count == 0) return Default;
        var close = Fit(points, YawFor(body), Default.Pitch);
        if (body.Members.Count > 0) return close.Zoom(1.15f, body.Size);
        var isUsual = MathF.Abs(close.Target.Y - Default.Target.Y) < close.Distance / 10 && Default.Distance / close.Distance is > 1.02f and < 1.8f;
        return isUsual ? Default : close.Zoom(UsualRoom, body.Size);
    }

    public static float YawFor(Rig body) => body.Members.Count > 0 ? SideYaw : Default.Yaw;

    public static Camera Fit(IReadOnlyList<Vector3> points, float yaw, float pitch)
    {
        var camera = new Camera(yaw, pitch, 1, Vector3.Zero);
        var (right, up) = camera.Sides;
        var middle = (points.Aggregate(Vector3.Min) + points.Aggregate(Vector3.Max)) / 2;
        var slope = Slope * 0.95f;
        for (var round = 0; round < 8; round++)
        {
            var distance = points.Max(p => MathF.Max(MathF.Abs(Vector3.Dot(p - middle, right)), MathF.Abs(Vector3.Dot(p - middle, up))) / slope
                - Vector3.Dot(p - middle, camera.Forward));
            camera = camera with { Distance = distance, Target = middle };
            var across = points.Select(p => Vector3.Dot(p - middle, right) / (distance + Vector3.Dot(p - middle, camera.Forward))).ToList();
            var along = points.Select(p => Vector3.Dot(p - middle, up) / (distance + Vector3.Dot(p - middle, camera.Forward))).ToList();
            middle += (right * (across.Min() + across.Max()) + up * (along.Min() + along.Max())) / 2 * distance;
        }
        return camera;
    }

    public Vector3 Forward
    {
        get
        {
            var yaw = Yaw * MathF.PI / 180;
            var pitch = Pitch * MathF.PI / 180;
            return new Vector3(-MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
        }
    }

    public static float Slope { get; } = MathF.Tan(FieldOfView * MathF.PI / 360);

    public (Vector3 Right, Vector3 Up) Sides
    {
        get
        {
            var right = Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));
            return (right, Vector3.Cross(right, Forward));
        }
    }

    public Vector3 Eye => Target - Forward * Distance;

    public Camera Orbit(float yaw, float pitch) => this with
    {
        Yaw = (Yaw + yaw) % 360,
        Pitch = Math.Clamp(Pitch + pitch, -89, 89),
    };

    public float Near => MathF.Min(NearLimit, Distance / 10);

    public Camera Zoom(float factor, float bodySize)
    {
        var (closest, furthest) = (MathF.Min(Distance, bodySize * ClosestShareOfBody), MathF.Max(Distance, bodySize * FurthestShareOfBody));
        return this with { Distance = Math.Clamp(Distance * factor, closest, furthest) };
    }
}
